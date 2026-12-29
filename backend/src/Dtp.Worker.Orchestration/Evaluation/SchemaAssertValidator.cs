using System.Text.Json;
using System.Text.Json.Nodes;
using Dtp.Shared.Tasks;
using Dtp.Worker.Executor;

namespace Dtp.Worker.Orchestration.Evaluation;

/// <summary>schemaAssert（04 §8.3、06 §4.3）：以 information_schema / pg_catalog 构造规范化描述后与 expect 比对。</summary>
public static class SchemaAssertValidator
{
    public static async Task<ValidatorOutcome> EvaluateAsync(JsonElement v, EvaluationContext ctx, CancellationToken ct)
    {
        var objectKind = CheckpointValidators.Str(v, "object");
        if (string.IsNullOrWhiteSpace(objectKind)) return ValidatorOutcome.Failed("schemaAssert 缺少 object");
        if (!v.TryGetProperty("expect", out var rawExpect) || rawExpect.ValueKind != JsonValueKind.Object)
        {
            return ValidatorOutcome.Failed("schemaAssert 缺少 expect");
        }
        var role = CheckpointValidators.Str(v, "role") ?? "primary";
        if (!ctx.TryGetSession(role, out var session)) return ValidatorOutcome.Failed("沙箱会话不存在");
        var match = CheckpointValidators.Str(v, "match") ?? "subset";

        string? Render(string? value)
        {
            if (value is null) return null;
            return PlaceholderRenderer.Render(value, ctx.Parameters);
        }

        // expect 里的字符串也要渲染（参数与 truth 均允许，truth 常用于行数/名称等期望）
        var expect = RenderExpect(rawExpect, ctx);
        var name = Render(CheckpointValidators.Str(v, "name")) ?? "";
        var schema = Render(CheckpointValidators.Str(v, "schema")) ?? "";
        var table = Render(CheckpointValidators.Str(v, "table")) ?? "";
        var mysql = session.Engine == "mysql";

        JsonNode? actual;
        string? specialFailure = null;
        switch (objectKind)
        {
            case "table":
                actual = await DescribeTableAsync(ctx, session, name, mysql, ct);
                break;
            case "column":
                actual = await DescribeColumnAsync(ctx, session, table, name, mysql, ct);
                break;
            case "index":
                actual = await DescribeIndexAsync(ctx, session, table, name, mysql, ct);
                break;
            case "foreignKey":
                actual = await DescribeForeignKeyAsync(ctx, session, table, name, mysql, ct);
                break;
            case "view":
                (actual, specialFailure) = await DescribeViewAsync(ctx, session, schema, name, mysql, ct);
                break;
            case "privilege":
                actual = await DescribePrivilegeAsync(ctx, session, Render(CheckpointValidators.Str(v, "user")) ?? "", Render(CheckpointValidators.Str(v, "privilege")) ?? "", Render(CheckpointValidators.Str(v, "object")) ?? "", mysql, ct);
                break;
            case "trigger":
                actual = await DescribeTriggerAsync(ctx, session, table, name, mysql, ct);
                break;
            default:
                return ValidatorOutcome.Failed($"不支持的 schemaAssert object：{objectKind}");
        }

        if (actual is null) return ValidatorOutcome.Fail($"{objectKind} 不存在：{name}");
        if (specialFailure is not null) return ValidatorOutcome.Fail(specialFailure);

        var expectNode = JsonNode.Parse(expect.GetRawText())!;
        var actualEl = JsonSerializer.SerializeToElement(actual);
        var expectedEl = JsonSerializer.SerializeToElement(expectNode);
        var met = CheckpointValidators.StructuralEquals(actualEl, expectedEl, subsetObject: match != "exact", "$", match != "exact");
        // view 的 definitionContains：字符串或字符串数组，要求全部出现（04 §8.3）
        if (objectKind == "view" && expectNode is JsonObject expObj && expObj.TryGetPropertyValue("definitionContains", out var dc) && dc is not null)
        {
            var definition = actual is JsonObject actualObj && actualObj.TryGetPropertyValue("_definition", out var defNode) ? defNode?.ToString() ?? "" : "";
            var patterns = dc is JsonArray arr ? arr.Select(x => x?.ToString() ?? "").ToList() : [dc.ToString()];
            var containsOk = patterns.All(p => definition.Contains(p, StringComparison.OrdinalIgnoreCase));
            expObj.Remove("definitionContains");
            var restEl = JsonSerializer.SerializeToElement(expObj);
            var exactBase = match == "exact";
            var actualForCompare = ((JsonObject)actual.DeepClone());
            actualForCompare.Remove("_definition");
            var restMet = CheckpointValidators.StructuralEquals(JsonSerializer.SerializeToElement(actualForCompare), restEl, subsetObject: !exactBase, "$", !exactBase);
            met = containsOk && restMet;
        }
        var preview = actual.ToJsonString();
        if (preview.Length > 600) preview = preview[..600];
        return new ValidatorOutcome(met, met ? $"{objectKind} 结构符合期望" : $"{objectKind} 结构不符合期望", preview);
    }

    // ---- table ----

    private static async Task<JsonNode?> DescribeTableAsync(EvaluationContext ctx, SandboxRoleSession s, string table, bool mysql, CancellationToken ct)
    {
        var t = Esc(table);
        if (mysql)
        {
            var cols = await Q(ctx, s, $"SELECT COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{t}' ORDER BY ORDINAL_POSITION", ct);
            if (cols.Rows.Count == 0) return null;
            var pk = await Q(ctx, s, $"SELECT COLUMN_NAME FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{t}' AND CONSTRAINT_NAME = 'PRIMARY' ORDER BY ORDINAL_POSITION", ct);
            var meta = await Q(ctx, s, $"SELECT ENGINE, TABLE_COLLATION FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{t}'", ct);
            var collation = meta.Rows.FirstOrDefault()?[1]?.ToString();
            return new JsonObject
            {
                ["name"] = table,
                ["columns"] = new JsonArray(cols.Rows.Select(r => (JsonNode?)JsonValue.Create(r[0]?.ToString())).ToArray()),
                ["primaryKey"] = new JsonArray(pk.Rows.Select(r => (JsonNode?)JsonValue.Create(r[0]?.ToString())).ToArray()),
                ["engine"] = meta.Rows.FirstOrDefault()?[0]?.ToString(),
                ["collation"] = collation,
                ["charset"] = collation?.Split('_')[0],
            };
        }
        else
        {
            var cols = await Q(ctx, s, $"SELECT column_name FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = '{t}' ORDER BY ordinal_position", ct);
            if (cols.Rows.Count == 0) return null;
            var pk = await Q(ctx, s,
                $"SELECT kcu.column_name FROM information_schema.table_constraints tc JOIN information_schema.key_column_usage kcu ON tc.constraint_name = kcu.constraint_name AND tc.table_schema = kcu.table_schema AND tc.table_name = kcu.table_name WHERE tc.constraint_type = 'PRIMARY KEY' AND tc.table_schema = current_schema() AND tc.table_name = '{t}' ORDER BY kcu.ordinal_position", ct);
            return new JsonObject
            {
                ["name"] = table,
                ["columns"] = new JsonArray(cols.Rows.Select(r => (JsonNode?)JsonValue.Create(r[0]?.ToString())).ToArray()),
                ["primaryKey"] = new JsonArray(pk.Rows.Select(r => (JsonNode?)JsonValue.Create(r[0]?.ToString())).ToArray()),
            };
        }
    }

    // ---- column ----

    private static async Task<JsonNode?> DescribeColumnAsync(EvaluationContext ctx, SandboxRoleSession s, string table, string column, bool mysql, CancellationToken ct)
    {
        var t = Esc(table);
        var c = Esc(column);
        if (mysql)
        {
            var r = await Q(ctx, s, $"""
                SELECT COLUMN_NAME, DATA_TYPE, COLUMN_TYPE, IS_NULLABLE, COLUMN_DEFAULT, EXTRA, COLUMN_KEY,
                       CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, COLUMN_COMMENT
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{t}' AND COLUMN_NAME = '{c}'
                """, ct);
            if (r.Rows.Count == 0) return null;
            var row = r.Rows[0];
            var extra = row[5]?.ToString() ?? "";
            return new JsonObject
            {
                ["name"] = row[0]?.ToString(),
                ["dataType"] = NormalizeDataType(row[1]?.ToString(), row[2]?.ToString()),
                ["columnType"] = row[2]?.ToString(),
                ["nullable"] = string.Equals(row[3]?.ToString(), "YES", StringComparison.OrdinalIgnoreCase),
                ["default"] = row[4]?.ToString(),
                ["autoIncrement"] = extra.Contains("auto_increment", StringComparison.OrdinalIgnoreCase),
                ["primaryKey"] = string.Equals(row[6]?.ToString(), "PRI", StringComparison.OrdinalIgnoreCase),
                ["maxLength"] = ToLong(row[7]),
                ["numericPrecision"] = ToLong(row[8]),
                ["numericScale"] = ToLong(row[9]),
                ["comment"] = row[10]?.ToString() ?? "",
            };
        }
        else
        {
            var r = await Q(ctx, s, $"""
                SELECT column_name, data_type, udt_name, is_nullable, column_default,
                       character_maximum_length, numeric_precision, numeric_scale, is_identity
                FROM information_schema.columns
                WHERE table_schema = current_schema() AND table_name = '{t}' AND column_name = '{c}'
                """, ct);
            if (r.Rows.Count == 0) return null;
            var row = r.Rows[0];
            var dataType = row[1]?.ToString();
            var udt = row[2]?.ToString();
            var isIdentity = string.Equals(row[8]?.ToString(), "YES", StringComparison.OrdinalIgnoreCase);
            var defaultText = row[4]?.ToString();
            return new JsonObject
            {
                ["name"] = row[0]?.ToString(),
                ["dataType"] = NormalizePgDataType(dataType, udt),
                ["udtName"] = udt,
                ["nullable"] = string.Equals(row[3]?.ToString(), "YES", StringComparison.OrdinalIgnoreCase),
                ["default"] = defaultText,
                ["autoIncrement"] = isIdentity || (defaultText?.StartsWith("nextval(", StringComparison.OrdinalIgnoreCase) ?? false),
                ["maxLength"] = ToLong(row[5]),
                ["numericPrecision"] = ToLong(row[6]),
                ["numericScale"] = ToLong(row[7]),
            };
        }
    }

    // ---- index ----

    private static async Task<JsonNode?> DescribeIndexAsync(EvaluationContext ctx, SandboxRoleSession s, string table, string index, bool mysql, CancellationToken ct)
    {
        var t = Esc(table);
        var i = Esc(index);
        if (mysql)
        {
            var r = await Q(ctx, s, $"""
                SELECT INDEX_NAME, COLUMN_NAME, NON_UNIQUE, INDEX_TYPE
                FROM information_schema.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{t}' AND INDEX_NAME = '{i}'
                ORDER BY SEQ_IN_INDEX
                """, ct);
            if (r.Rows.Count == 0) return null;
            var columns = r.Rows.Select(x => x[1]?.ToString() ?? "").ToList();
            var nonUnique = string.Equals(r.Rows[0][2]?.ToString(), "1", StringComparison.Ordinal) || r.Rows[0][2]?.ToString() == "1";
            return new JsonObject
            {
                ["name"] = index,
                ["table"] = table,
                ["columns"] = new JsonArray(columns.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
                ["unique"] = !nonUnique,
                ["primary"] = string.Equals(index, "PRIMARY", StringComparison.OrdinalIgnoreCase),
                ["method"] = r.Rows[0][3]?.ToString()?.ToLowerInvariant(),
            };
        }
        else
        {
            var r = await Q(ctx, s, $"""
                SELECT i.relname, ix.indisunique, ix.indisprimary, am.amname,
                       array_to_string(array_agg(a.attname ORDER BY k.ord), ',')
                FROM pg_class t
                JOIN pg_namespace ns ON ns.oid = t.relnamespace
                JOIN pg_index ix ON ix.indrelid = t.oid
                JOIN pg_class i ON i.oid = ix.indexrelid
                JOIN pg_am am ON am.oid = i.relam
                JOIN LATERAL unnest(ix.indkey) WITH ORDINALITY AS k(attnum, ord) ON TRUE
                JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
                WHERE t.relname = '{t}' AND i.relname = '{i}' AND ns.nspname = current_schema()
                GROUP BY i.relname, ix.indisunique, ix.indisprimary, am.amname
                """, ct);
            if (r.Rows.Count == 0) return null;
            var row = r.Rows[0];
            var cols = row[4]?.ToString()?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
            return new JsonObject
            {
                ["name"] = index,
                ["table"] = table,
                ["columns"] = new JsonArray(cols.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
                ["unique"] = row[1]?.ToString() is "t" or "True" or "true",
                ["primary"] = row[2]?.ToString() is "t" or "True" or "true",
                ["method"] = row[3]?.ToString()?.ToLowerInvariant(),
            };
        }
    }

    // ---- foreignKey ----

    private static async Task<JsonNode?> DescribeForeignKeyAsync(EvaluationContext ctx, SandboxRoleSession s, string table, string fk, bool mysql, CancellationToken ct)
    {
        var t = Esc(table);
        var f = Esc(fk);
        if (mysql)
        {
            var r = await Q(ctx, s, $"""
                SELECT CONSTRAINT_NAME, COLUMN_NAME, REFERENCED_TABLE_NAME, REFERENCED_COLUMN_NAME, ORDINAL_POSITION
                FROM information_schema.KEY_COLUMN_USAGE
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{t}' AND CONSTRAINT_NAME = '{f}' AND REFERENCED_TABLE_NAME IS NOT NULL
                ORDER BY ORDINAL_POSITION
                """, ct);
            if (r.Rows.Count == 0) return null;
            var rules = await Q(ctx, s, $"""
                SELECT UPDATE_RULE, DELETE_RULE FROM information_schema.REFERENTIAL_CONSTRAINTS
                WHERE CONSTRAINT_SCHEMA = DATABASE() AND CONSTRAINT_NAME = '{f}' AND TABLE_NAME = '{t}'
                """, ct);
            return new JsonObject
            {
                ["name"] = fk,
                ["table"] = table,
                ["columns"] = new JsonArray(r.Rows.Select(x => (JsonNode?)JsonValue.Create(x[1]?.ToString())).ToArray()),
                ["referencedTable"] = r.Rows[0][2]?.ToString(),
                ["referencedColumns"] = new JsonArray(r.Rows.Select(x => (JsonNode?)JsonValue.Create(x[3]?.ToString())).ToArray()),
                ["onUpdate"] = rules.Rows.FirstOrDefault()?[0]?.ToString(),
                ["onDelete"] = rules.Rows.FirstOrDefault()?[1]?.ToString(),
            };
        }
        else
        {
            var r = await Q(ctx, s, $"""
                SELECT con.conname, a.attname, rt.relname, ra.attname, con.confupdtype, con.confdeltype
                FROM pg_constraint con
                JOIN pg_class t ON t.oid = con.conrelid
                JOIN pg_namespace ns ON ns.oid = t.relnamespace
                JOIN pg_class rt ON rt.oid = con.confrelid
                JOIN LATERAL unnest(con.conkey) WITH ORDINALITY AS k(attnum, ord) ON TRUE
                JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
                JOIN LATERAL unnest(con.confkey) WITH ORDINALITY AS rk(attnum, ord) ON rk.ord = k.ord
                JOIN pg_attribute ra ON ra.attrelid = rt.oid AND ra.attnum = rk.attnum
                WHERE con.contype = 'f' AND t.relname = '{t}' AND con.conname = '{f}' AND ns.nspname = current_schema()
                ORDER BY k.ord
                """, ct);
            if (r.Rows.Count == 0) return null;
            return new JsonObject
            {
                ["name"] = fk,
                ["table"] = table,
                ["columns"] = new JsonArray(r.Rows.Select(x => (JsonNode?)JsonValue.Create(x[1]?.ToString())).ToArray()),
                ["referencedTable"] = r.Rows[0][2]?.ToString(),
                ["referencedColumns"] = new JsonArray(r.Rows.Select(x => (JsonNode?)JsonValue.Create(x[3]?.ToString())).ToArray()),
                ["onUpdate"] = PgFkAction(r.Rows[0][4]?.ToString()),
                ["onDelete"] = PgFkAction(r.Rows[0][5]?.ToString()),
            };
        }
    }

    private static string? PgFkAction(string? code) => code switch
    {
        "a" => "NO ACTION",
        "r" => "RESTRICT",
        "c" => "CASCADE",
        "n" => "SET NULL",
        "d" => "SET DEFAULT",
        _ => code,
    };

    // ---- view ----

    private static async Task<(JsonNode? Actual, string? SpecialFailure)> DescribeViewAsync(
        EvaluationContext ctx, SandboxRoleSession s, string schema, string view, bool mysql, CancellationToken ct)
    {
        var v = Esc(view);
        SandboxQueryResult viewRow;
        if (mysql)
        {
            viewRow = await Q(ctx, s, $"SELECT VIEW_DEFINITION FROM information_schema.VIEWS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{v}'", ct);
        }
        else
        {
            viewRow = await Q(ctx, s, $"SELECT pg_get_viewdef('{v}'::regclass, true)", ct);
        }
        if (viewRow.Rows.Count == 0) return (null, null);
        var definition = viewRow.Rows[0][0]?.ToString() ?? "";
        var actual = new JsonObject { ["name"] = view, ["_definition"] = definition };
        return (actual, null);
    }

    // ---- privilege ----

    private static async Task<JsonNode?> DescribePrivilegeAsync(
        EvaluationContext ctx, SandboxRoleSession s, string user, string privilege, string target, bool mysql, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(privilege)) return null;
        var priv = privilege.ToUpperInvariant();
        if (mysql)
        {
            var u = Esc(user);
            var p = Esc(priv);
            SandboxQueryResult r;
            if (target is "*.*" or "")
            {
                r = await Q(ctx, s, $"SELECT COUNT(*) FROM information_schema.USER_PRIVILEGES WHERE GRANTEE LIKE \"'%{u}%'@%\" AND PRIVILEGE_TYPE = '{p}'", ct);
            }
            else if (target.EndsWith(".*", StringComparison.Ordinal))
            {
                var db = Esc(target[..^2]);
                r = await Q(ctx, s, $"SELECT COUNT(*) FROM information_schema.SCHEMA_PRIVILEGES WHERE GRANTEE LIKE \"'%{u}%'@%\" AND PRIVILEGE_TYPE = '{p}' AND TABLE_SCHEMA = '{db}'", ct);
            }
            else
            {
                var parts = target.Split('.', 2);
                var db = Esc(parts[0]);
                var tbl = Esc(parts[1]);
                r = await Q(ctx, s, $"SELECT COUNT(*) FROM information_schema.TABLE_PRIVILEGES WHERE GRANTEE LIKE \"'%{u}%'@%\" AND PRIVILEGE_TYPE = '{p}' AND TABLE_SCHEMA = '{db}' AND TABLE_NAME = '{tbl}'", ct);
            }
            var present = (ToLong(r.Rows.FirstOrDefault()?[0]) ?? 0) > 0;
            return new JsonObject { ["user"] = user, ["privilege"] = priv, ["object"] = target, ["present"] = present };
        }
        else
        {
            var u = Esc(user);
            var p = Esc(priv);
            var r = target is "*.*" or ""
                ? await Q(ctx, s, $"SELECT rolsuper, rolcreatedb, rolcreaterole FROM pg_roles WHERE rolname = '{u}'", ct)
                : await Q(ctx, s, $"SELECT COUNT(*) FROM information_schema.role_table_grants WHERE grantee = '{u}' AND privilege_type = '{p}' AND '{Esc(target.Split('.', 2).Last())}' = table_name", ct);
            bool present;
            if (target is "*.*" or "")
            {
                var row = r.Rows.FirstOrDefault();
                if (row is null) return null;
                present = priv switch
                {
                    "SUPERUSER" => row[0]?.ToString() is "t" or "True" or "true",
                    "CREATEDB" => row[1]?.ToString() is "t" or "True" or "true",
                    "CREATEROLE" => row[2]?.ToString() is "t" or "True" or "true",
                    _ => false,
                };
            }
            else
            {
                present = (ToLong(r.Rows.FirstOrDefault()?[0]) ?? 0) > 0;
            }
            return new JsonObject { ["user"] = user, ["privilege"] = priv, ["object"] = target, ["present"] = present };
        }
    }

    // ---- trigger ----

    private static async Task<JsonNode?> DescribeTriggerAsync(EvaluationContext ctx, SandboxRoleSession s, string table, string trigger, bool mysql, CancellationToken ct)
    {
        var t = Esc(table);
        var tr = Esc(trigger);
        if (mysql)
        {
            var r = await Q(ctx, s, $"""
                SELECT ACTION_TIMING, EVENT_MANIPULATION, EVENT_OBJECT_TABLE, ACTION_ORIENTATION
                FROM information_schema.TRIGGERS
                WHERE TRIGGER_SCHEMA = DATABASE() AND TRIGGER_NAME = '{tr}'
                """, ct);
            if (r.Rows.Count == 0) return null;
            var row = r.Rows[0];
            return new JsonObject
            {
                ["name"] = trigger,
                ["table"] = row[2]?.ToString(),
                ["timing"] = row[0]?.ToString()?.ToUpperInvariant(),
                ["event"] = row[1]?.ToString()?.ToUpperInvariant(),
                ["enabled"] = true,
            };
        }
        else
        {
            var r = await Q(ctx, s, $"""
                SELECT c.relname, tg.tgenabled, tg.tgtype
                FROM pg_trigger tg JOIN pg_class c ON c.oid = tg.tgrelid
                WHERE tg.tgname = '{tr}' AND c.relname = '{t}' AND NOT tg.tgisinternal
                """, ct);
            if (r.Rows.Count == 0) return null;
            var row = r.Rows[0];
            var tgtype = ToLong(row[2]) ?? 0;
            var events = new List<string>();
            if ((tgtype & 4) != 0) events.Add("INSERT");
            if ((tgtype & 8) != 0) events.Add("DELETE");
            if ((tgtype & 16) != 0) events.Add("UPDATE");
            if ((tgtype & 32) != 0) events.Add("TRUNCATE");
            var timing = (tgtype & 2) != 0 ? "BEFORE" : "AFTER";
            return new JsonObject
            {
                ["name"] = trigger,
                ["table"] = row[0]?.ToString(),
                ["timing"] = timing,
                ["events"] = new JsonArray(events.Select(e => (JsonNode?)JsonValue.Create(e)).ToArray()),
                ["enabled"] = row[1]?.ToString() != "D",
            };
        }
    }

    // ---- helpers ----

    private static readonly Dictionary<string, string> PgTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["int4"] = "integer",
        ["int8"] = "bigint",
        ["int2"] = "smallint",
        ["varchar"] = "character varying",
        ["bpchar"] = "character",
        ["bool"] = "boolean",
        ["timestamptz"] = "timestamp with time zone",
        ["timestamp"] = "timestamp without time zone",
        ["float8"] = "double precision",
        ["float4"] = "real",
        ["numeric"] = "numeric",
        ["text"] = "text",
        ["jsonb"] = "jsonb",
        ["json"] = "json",
        ["date"] = "date",
        ["time"] = "time without time zone",
    };

    public static string NormalizeDataType(string? dataType, string? columnType)
    {
        var dt = (dataType ?? "").ToLowerInvariant();
        // tinyint(1) 视作 boolean（MySQL 常见约定）
        if (dt == "tinyint" && columnType is not null && columnType.StartsWith("tinyint(1)", StringComparison.OrdinalIgnoreCase))
        {
            return "boolean";
        }
        return dt switch
        {
            "int" or "integer" => "integer",
            "bigint" => "bigint",
            "smallint" => "smallint",
            "tinyint" => "tinyint",
            "decimal" or "numeric" => "decimal",
            "double" or "double precision" => "double",
            "float" => "float",
            "varchar" or "character varying" => "varchar",
            "char" or "character" => "char",
            "text" => "text",
            "datetime" => "datetime",
            "timestamp" or "timestamp without time zone" => "timestamp",
            "timestamptz" or "timestamp with time zone" => "timestamptz",
            "date" => "date",
            "json" => "json",
            "jsonb" => "jsonb",
            "boolean" or "bool" => "boolean",
            _ => dt,
        };
    }

    public static string NormalizePgDataType(string? informationSchemaType, string? udtName)
    {
        var t = (informationSchemaType ?? "").ToLowerInvariant();
        if (t == "user-defined" && !string.IsNullOrEmpty(udtName))
        {
            return NormalizeDataType(udtName, null);
        }
        return NormalizeDataType(t, null);
    }

    private static JsonElement RenderExpect(JsonElement expect, EvaluationContext ctx)
    {
        object? Convert(JsonElement el) => el.ValueKind switch
        {
            JsonValueKind.String => PlaceholderRenderer.Render(el.GetString() ?? "", ctx.Parameters, null, ctx.Truth, allowTruth: true),
            JsonValueKind.Number => el.TryGetDecimal(out var d) ? d : el.GetRawText(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            JsonValueKind.Array => el.EnumerateArray().Select(Convert).ToList(),
            JsonValueKind.Object => el.EnumerateObject().ToDictionary(p => p.Name, p => Convert(p.Value)),
            _ => null,
        };
        return JsonSerializer.SerializeToElement(Convert(expect));
    }

    private static string Esc(string value) => value.Replace("\\", "\\\\").Replace("'", "''");

    private static long? ToLong(object? value)
    {
        if (value is null) return null;
        if (value is long l) return l;
        if (value is decimal d) return (long)d;
        return long.TryParse(value.ToString(), out var parsed) ? parsed : null;
    }

    private static async Task<SandboxQueryResult> Q(EvaluationContext ctx, SandboxRoleSession s, string sql, CancellationToken ct) =>
        await ctx.Db.QueryReadOnlyAsync(s, sql, TimeSpan.FromSeconds(10), ct);
}
