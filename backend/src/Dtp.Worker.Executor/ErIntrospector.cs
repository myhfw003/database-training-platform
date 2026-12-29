using System.Text.Json.Nodes;

namespace Dtp.Worker.Executor;

/// <summary>
/// 反向导入（01 F-05-02、02 §3.2）：一律走 information_schema / pg_catalog，不解析 DDL 文本。
/// 输出与 DdlGenerator 相同的规范模型 JSON。
/// </summary>
public sealed class ErIntrospector(SandboxDbClient db)
{
    public async Task<JsonObject> IntrospectAsync(SandboxRoleSession session, CancellationToken ct)
    {
        var mysql = session.Engine == "mysql";
        var tables = new JsonArray();

        if (mysql)
        {
            var tableRows = await db.QueryReadOnlyAsync(session,
                "SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE' ORDER BY TABLE_NAME",
                TimeSpan.FromSeconds(10), ct);
            foreach (var t in tableRows.Rows)
            {
                var tableName = t[0]?.ToString() ?? "";
                var table = await IntrospectMysqlTableAsync(session, tableName, ct);
                tables.Add(table);
            }
        }
        else
        {
            var tableRows = await db.QueryReadOnlyAsync(session,
                "SELECT table_name FROM information_schema.tables WHERE table_schema = current_schema() AND table_type = 'BASE TABLE' ORDER BY table_name",
                TimeSpan.FromSeconds(10), ct);
            foreach (var t in tableRows.Rows)
            {
                var tableName = t[0]?.ToString() ?? "";
                var table = await IntrospectPgTableAsync(session, tableName, ct);
                tables.Add(table);
            }
        }

        return new JsonObject { ["tables"] = tables };
    }

    private async Task<JsonObject> IntrospectMysqlTableAsync(SandboxRoleSession session, string tableName, CancellationToken ct)
    {
        var t = Esc(tableName);
        var cols = await db.QueryReadOnlyAsync(session, $"""
            SELECT COLUMN_NAME, DATA_TYPE, COLUMN_TYPE, IS_NULLABLE, COLUMN_DEFAULT, EXTRA, COLUMN_KEY, COLUMN_COMMENT
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{t}'
            ORDER BY ORDINAL_POSITION
            """, TimeSpan.FromSeconds(10), ct);
        var columns = new JsonArray();
        foreach (var row in cols.Rows)
        {
            var dataType = row[1]?.ToString() ?? "";
            var columnType = row[2]?.ToString() ?? "";
            var extra = row[5]?.ToString() ?? "";
            columns.Add(new JsonObject
            {
                ["name"] = row[0]?.ToString(),
                ["type"] = CanonicalMysqlType(dataType, columnType),
                ["nullable"] = string.Equals(row[3]?.ToString(), "YES", StringComparison.OrdinalIgnoreCase),
                ["primaryKey"] = string.Equals(row[6]?.ToString(), "PRI", StringComparison.OrdinalIgnoreCase),
                ["autoIncrement"] = extra.Contains("auto_increment", StringComparison.OrdinalIgnoreCase),
                ["default"] = row[4]?.ToString(),
                ["comment"] = string.IsNullOrEmpty(row[7]?.ToString()) ? null : row[7]?.ToString(),
            });
        }

        var indexes = new JsonArray();
        var st = await db.QueryReadOnlyAsync(session, $"""
            SELECT INDEX_NAME, COLUMN_NAME, NON_UNIQUE
            FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{t}'
            ORDER BY INDEX_NAME, SEQ_IN_INDEX
            """, TimeSpan.FromSeconds(10), ct);
        foreach (var group in st.Rows.GroupBy(r => r[0]?.ToString() ?? ""))
        {
            if (group.Key == "PRIMARY") continue;
            var unique = group.All(r => r[2]?.ToString() is not ("1" or "true"));
            var indexCols = group.Select(r => r[1]?.ToString() ?? "").ToList();
            var index = new JsonObject
            {
                ["name"] = group.Key,
                ["columns"] = new JsonArray(indexCols.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
                ["unique"] = unique,
            };
            if (unique && indexCols.Count == 1)
            {
                // 单列唯一索引折叠为列属性 unique
                foreach (var col in columns.OfType<JsonObject>())
                {
                    if (col["name"]?.ToString() == indexCols[0]) col["unique"] = true;
                }
                continue;
            }
            indexes.Add(index);
        }

        var foreignKeys = new JsonArray();
        var fk = await db.QueryReadOnlyAsync(session, $"""
            SELECT k.CONSTRAINT_NAME, k.COLUMN_NAME, k.REFERENCED_TABLE_NAME, k.REFERENCED_COLUMN_NAME, r.UPDATE_RULE, r.DELETE_RULE
            FROM information_schema.KEY_COLUMN_USAGE k
            JOIN information_schema.REFERENTIAL_CONSTRAINTS r
              ON r.CONSTRAINT_SCHEMA = k.CONSTRAINT_SCHEMA AND r.CONSTRAINT_NAME = k.CONSTRAINT_NAME
            WHERE k.TABLE_SCHEMA = DATABASE() AND k.TABLE_NAME = '{t}' AND k.REFERENCED_TABLE_NAME IS NOT NULL
            ORDER BY k.CONSTRAINT_NAME, k.ORDINAL_POSITION
            """, TimeSpan.FromSeconds(10), ct);
        foreach (var group in fk.Rows.GroupBy(r => r[0]?.ToString() ?? ""))
        {
            var first = group.First();
            foreignKeys.Add(new JsonObject
            {
                ["name"] = group.Key,
                ["columns"] = new JsonArray(group.Select(r => (JsonNode?)JsonValue.Create(r[1]?.ToString())).ToArray()),
                ["referencedTable"] = first[2]?.ToString(),
                ["referencedColumns"] = new JsonArray(group.Select(r => (JsonNode?)JsonValue.Create(r[3]?.ToString())).ToArray()),
                ["onUpdate"] = first[4]?.ToString(),
                ["onDelete"] = first[5]?.ToString(),
            });
        }

        return new JsonObject
        {
            ["name"] = tableName,
            ["columns"] = columns,
            ["indexes"] = indexes,
            ["foreignKeys"] = foreignKeys,
        };
    }

    private async Task<JsonObject> IntrospectPgTableAsync(SandboxRoleSession session, string tableName, CancellationToken ct)
    {
        var t = Esc(tableName);
        var cols = await db.QueryReadOnlyAsync(session, $"""
            SELECT c.column_name, c.data_type, c.udt_name, c.is_nullable, c.column_default,
                   c.character_maximum_length, c.numeric_precision, c.numeric_scale, c.is_identity,
                   EXISTS (
                     SELECT 1 FROM information_schema.table_constraints tc
                     JOIN information_schema.key_column_usage kcu
                       ON tc.constraint_name = kcu.constraint_name AND tc.table_schema = kcu.table_schema
                     WHERE tc.constraint_type = 'PRIMARY KEY' AND tc.table_schema = current_schema()
                       AND tc.table_name = c.table_name AND kcu.column_name = c.column_name
                   ) AS is_pk
            FROM information_schema.columns c
            WHERE c.table_schema = current_schema() AND c.table_name = '{t}'
            ORDER BY c.ordinal_position
            """, TimeSpan.FromSeconds(10), ct);
        var columns = new JsonArray();
        foreach (var row in cols.Rows)
        {
            var type = CanonicalPgType(row[1]?.ToString(), row[2]?.ToString(), row[5], row[6], row[7]);
            var defaultText = row[4]?.ToString();
            var isIdentity = string.Equals(row[8]?.ToString(), "YES", StringComparison.OrdinalIgnoreCase);
            columns.Add(new JsonObject
            {
                ["name"] = row[0]?.ToString(),
                ["type"] = type,
                ["nullable"] = string.Equals(row[3]?.ToString(), "YES", StringComparison.OrdinalIgnoreCase),
                ["primaryKey"] = row[9]?.ToString() is "t" or "true" or "True",
                ["autoIncrement"] = isIdentity || (defaultText?.StartsWith("nextval(", StringComparison.OrdinalIgnoreCase) ?? false),
                ["default"] = defaultText?.StartsWith("nextval(", StringComparison.OrdinalIgnoreCase) == true ? null : defaultText,
            });
        }

        var indexes = new JsonArray();
        var idx = await db.QueryReadOnlyAsync(session, $"""
            SELECT i.relname, ix.indisunique, ix.indisprimary,
                   array_to_string(array_agg(a.attname ORDER BY k.ord), ',')
            FROM pg_class t
            JOIN pg_namespace ns ON ns.oid = t.relnamespace
            JOIN pg_index ix ON ix.indrelid = t.oid
            JOIN pg_class i ON i.oid = ix.indexrelid
            JOIN LATERAL unnest(ix.indkey) WITH ORDINALITY AS k(attnum, ord) ON TRUE
            JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
            WHERE t.relname = '{t}' AND ns.nspname = current_schema() AND NOT ix.indisprimary
            GROUP BY i.relname, ix.indisunique, ix.indisprimary
            """, TimeSpan.FromSeconds(10), ct);
        foreach (var row in idx.Rows)
        {
            var indexCols = row[3]?.ToString()?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
            if (indexCols.Length == 1 && row[1]?.ToString() is "t" or "true" or "True")
            {
                foreach (var col in columns.OfType<JsonObject>())
                {
                    if (col["name"]?.ToString() == indexCols[0]) col["unique"] = true;
                }
                continue;
            }
            indexes.Add(new JsonObject
            {
                ["name"] = row[0]?.ToString(),
                ["columns"] = new JsonArray(indexCols.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
                ["unique"] = row[1]?.ToString() is "t" or "true" or "True",
            });
        }

        var foreignKeys = new JsonArray();
        var fk = await db.QueryReadOnlyAsync(session, $"""
            SELECT con.conname, a.attname, rt.relname, ra.attname
            FROM pg_constraint con
            JOIN pg_class t ON t.oid = con.conrelid
            JOIN pg_namespace ns ON ns.oid = t.relnamespace
            JOIN pg_class rt ON rt.oid = con.confrelid
            JOIN LATERAL unnest(con.conkey) WITH ORDINALITY AS k(attnum, ord) ON TRUE
            JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
            JOIN LATERAL unnest(con.confkey) WITH ORDINALITY AS rk(attnum, ord) ON rk.ord = k.ord
            JOIN pg_attribute ra ON ra.attrelid = rt.oid AND ra.attnum = rk.attnum
            WHERE con.contype = 'f' AND t.relname = '{t}' AND ns.nspname = current_schema()
            ORDER BY con.conname, k.ord
            """, TimeSpan.FromSeconds(10), ct);
        foreach (var group in fk.Rows.GroupBy(r => r[0]?.ToString() ?? ""))
        {
            foreignKeys.Add(new JsonObject
            {
                ["name"] = group.Key,
                ["columns"] = new JsonArray(group.Select(r => (JsonNode?)JsonValue.Create(r[1]?.ToString())).ToArray()),
                ["referencedTable"] = group.First()[2]?.ToString(),
                ["referencedColumns"] = new JsonArray(group.Select(r => (JsonNode?)JsonValue.Create(r[3]?.ToString())).ToArray()),
            });
        }

        return new JsonObject
        {
            ["name"] = tableName,
            ["columns"] = columns,
            ["indexes"] = indexes,
            ["foreignKeys"] = foreignKeys,
        };
    }

    public static string CanonicalMysqlType(string dataType, string columnType)
    {
        var dt = dataType.ToLowerInvariant();
        if (dt == "tinyint" && columnType.StartsWith("tinyint(1)", StringComparison.OrdinalIgnoreCase)) return "boolean";
        return dt switch
        {
            "int" or "integer" => "int",
            "bigint" => "bigint",
            "smallint" => "smallint",
            "tinyint" => "tinyint",
            "decimal" or "numeric" => $"decimal({ExtractArgs(columnType) ?? "10,2"})",
            "varchar" => $"varchar({ExtractArgs(columnType) ?? "255"})",
            "char" => $"char({ExtractArgs(columnType) ?? "1"})",
            "text" => "text",
            "date" => "date",
            "datetime" => "datetime",
            "timestamp" => "timestamp",
            "json" => "json",
            "double" => "double",
            "float" => "float",
            _ => dt,
        };
    }

    public static string CanonicalPgType(string? infoType, string? udtName, object? maxLength, object? precision, object? scale)
    {
        var udt = (udtName ?? "").ToLowerInvariant();
        return udt switch
        {
            "int4" => "int",
            "int8" => "bigint",
            "int2" => "smallint",
            "bool" => "boolean",
            "varchar" => maxLength is null ? "varchar(255)" : $"varchar({maxLength})",
            "bpchar" => maxLength is null ? "char(1)" : $"char({maxLength})",
            "text" => "text",
            "numeric" => precision is null ? "decimal(10,2)" : $"decimal({precision},{scale ?? "0"})",
            "float8" => "double",
            "float4" => "float",
            "date" => "date",
            "timestamp" => "timestamp",
            "timestamptz" => "timestamptz",
            "json" => "json",
            "jsonb" => "jsonb",
            "uuid" => "uuid",
            _ => (infoType ?? udt).ToLowerInvariant(),
        };
    }

    private static string? ExtractArgs(string columnType)
    {
        var open = columnType.IndexOf('(');
        var close = columnType.LastIndexOf(')');
        if (open < 0 || close <= open) return null;
        var inner = columnType[(open + 1)..close];
        // int(11) 之类无意义宽度不用于 decimal/varchar/char，调用方只在需要时传
        return inner;
    }

    private static string Esc(string value) => value.Replace("\\", "\\\\").Replace("'", "''");
}
