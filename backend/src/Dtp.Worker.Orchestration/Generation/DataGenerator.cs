using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dtp.Shared.Tasks;
using Dtp.Worker.Executor;

namespace Dtp.Worker.Orchestration.Generation;

public sealed record GeneratedDataset(
    string Dataset, string? Schema, string Table, bool TruncateFirst,
    List<string> Columns, List<object?[]> Rows, JsonObject Truth);

/// <summary>
/// 内置数据生成器（06 附录 A、§3）：确定性随机序列（rand("seed:"+dataset, counter)），
/// 生成行数据并据实计算真值（rowCount / agg / distinct）；写入由 SqlBatchWriter 分引擎生成。
/// </summary>
public static class DataGenerator
{
    public static JsonNode ParseYaml(string yaml) => Dtp.Shared.YamlJson.Parse(yaml) ?? new JsonObject();

    public static GeneratedDataset Generate(JsonNode dataset, uint seed)
    {
        var root = dataset.AsObject();
        var name = Str(root, "dataset") ?? throw new InvalidOperationException("seed 规则缺少 dataset");
        var rowsLong = Int(root, "rows") ?? 0;
        if (rowsLong < 0 || rowsLong > 5_000_000) throw new InvalidOperationException($"rows 超出范围：{rowsLong}");
        var rows = (int)rowsLong;
        var truncateFirst = Bool(root, "truncateFirst") ?? true;
        var tableObj = root["table"]?.AsObject() ?? throw new InvalidOperationException("seed 规则缺少 table");
        var table = Str(tableObj, "name") ?? throw new InvalidOperationException("seed 规则缺少 table.name");
        var schema = Str(tableObj, "schema");
        var columnsSpec = root["columns"]?.AsArray() ?? throw new InvalidOperationException("seed 规则缺少 columns");

        var columns = columnsSpec.Select(c => c!.AsObject()).ToList();
        var columnsInfo = columns.Select(c => new
        {
            Name = Str(c, "name") ?? throw new InvalidOperationException("列缺少 name"),
            Type = Str(c, "type") ?? throw new InvalidOperationException("列缺少 type"),
            Raw = c,
        }).ToList();
        var colNames = columnsInfo.Select(c => c.Name).ToList();
        var names = new List<object?[]>(rows);
        // 每行的随机值消耗量固定（每列最多 3 个随机数），保证同 seed 可复现且不随行号漂移
        const int DrawsPerRow = 3;
        long counter = 0;
        ulong NextRandom() => ParamDeriver.Rand(seed, "seed:" + name, checked((int)counter++));

        var totals = columnsInfo.ToDictionary(c => c.Name, _ => 0m);
        var counts = columnsInfo.ToDictionary(c => c.Name, _ => 0);
        var mins = columnsInfo.ToDictionary(c => c.Name, _ => 0m);
        var maxs = columnsInfo.ToDictionary(c => c.Name, _ => 0m);
        var distinct = columnsInfo.ToDictionary(c => c.Name, _ => new HashSet<string>(StringComparer.Ordinal));
        var numericCols = new HashSet<string>();

        for (var rowIndex = 0; rowIndex < rows; rowIndex++)
        {
            var row = new object?[columnsInfo.Count];
            for (var ci = 0; ci < columnsInfo.Count; ci++)
            {
                var col = columnsInfo[ci];
                var r = col.Raw;
                var nullable = Int(r, "nullablePercent") ?? 0;
                var skipValue = nullable > 0 && (int)(NextRandom() % 100) < nullable;
                if (skipValue && col.Type != "sequence")
                {
                    row[ci] = null;
                    continue;
                }

                var value = GenerateValue(col.Type, r, rowIndex + 1, NextRandom);
                row[ci] = value;
                if (value is null) continue;
                distinct[col.Name].Add(ValueKey(value));
                if (TryDecimal(value, out var number))
                {
                    numericCols.Add(col.Name);
                    counts[col.Name]++;
                    totals[col.Name] += number;
                    if (counts[col.Name] == 1)
                    {
                        mins[col.Name] = maxs[col.Name] = number;
                    }
                    else
                    {
                        if (number < mins[col.Name]) mins[col.Name] = number;
                        if (number > maxs[col.Name]) maxs[col.Name] = number;
                    }
                }
            }
            names.Add(row);
            // 保证每行消耗相同数量的随机数（固定序列步长）
            var expectedCounter = (long)(rowIndex + 1) * (columnsInfo.Count * DrawsPerRow);
            if (counter < expectedCounter) counter = expectedCounter;
        }

        var truth = new JsonObject
        {
            [name + ".rowCount"] = rows,
        };
        foreach (var col in columnsInfo)
        {
            truth[$"{name}.distinct.{col.Name}"] = distinct[col.Name].Count;
            truth[$"{name}.agg.{col.Name}.count"] = counts[col.Name];
            if (numericCols.Contains(col.Name))
            {
                truth[$"{name}.agg.{col.Name}.sum"] = TrimDecimal(totals[col.Name]);
                truth[$"{name}.agg.{col.Name}.min"] = mins[col.Name];
                truth[$"{name}.agg.{col.Name}.max"] = maxs[col.Name];
            }
        }

        return new GeneratedDataset(name, schema, table, truncateFirst, colNames, names, truth);
    }

    private static object? GenerateValue(string type, JsonObject spec, int rowNumber, Func<ulong> next)
    {
        switch (type)
        {
            case "sequence":
                return (long)rowNumber;
            case "int":
            {
                var min = (long)(Num(spec, "min") ?? 0);
                var max = (long)(Num(spec, "max") ?? min);
                if (max < min) (min, max) = (max, min);
                var distribution = Str(spec, "distribution") ?? "uniform";
                var r = next();
                var span = (ulong)(max - min) + 1;
                if (distribution == "normal")
                {
                    var mean = Num(spec, "mean") is { } meanValue ? (double)meanValue : (min + max) / 2.0;
                    var std = Num(spec, "std") is { } stdValue ? (double)stdValue : Math.Max(1.0, (max - min) / 6.0);
                    var u1 = Math.Max(1e-12, (r + 1) / (double)ulong.MaxValue);
                    var u2 = (next() + 1) / (double)ulong.MaxValue;
                    var z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                    return (long)Math.Clamp(Math.Round(mean + z * std), min, max);
                }
                if (distribution == "zipf")
                {
                    // 倾斜分布：越靠近 min 越密集
                    var u = (r % 1_000_000) / 1_000_000.0;
                    return min + (long)(Math.Pow(u, 2.5) * (span - 1));
                }
                return min + (long)(r % span);
            }
            case "decimal":
            {
                var min = Num(spec, "min") ?? 0m;
                var max = Num(spec, "max") ?? min;
                var scale = (int)(Int(spec, "scale") ?? 2);
                var factor = (decimal)Math.Pow(10, scale);
                var minUnits = (long)Math.Round(min * factor);
                var maxUnits = (long)Math.Round(max * factor);
                if (maxUnits < minUnits) (minUnits, maxUnits) = (maxUnits, minUnits);
                var units = minUnits + (long)(next() % ((ulong)(maxUnits - minUnits) + 1));
                return Math.Round(units / factor, (int)Math.Clamp(scale, 0, 6), MidpointRounding.AwayFromZero);
            }
            case "string":
            {
                var pattern = Str(spec, "pattern") ?? "S-{n}";
                return RenderStringPattern(pattern, rowNumber, next);
            }
            case "choice":
            {
                var values = spec["values"]?.AsArray()?.Select(v => v?.ToString() ?? "").ToList() ?? [];
                if (values.Count == 0) return null;
                var weights = spec["weights"]?.AsArray()?.Select(ReadDouble).ToList();
                if (weights is null || weights.Count != values.Count)
                {
                    return values[(int)(next() % (ulong)values.Count)];
                }
                var total = weights.Sum();
                var pick = (next() % 1_000_000) / 1_000_000.0 * total;
                double acc = 0;
                for (var i = 0; i < values.Count; i++)
                {
                    acc += weights[i];
                    if (pick < acc) return values[i];
                }
                return values[^1];
            }
            case "datetime":
            {
                var min = ParseTime(Str(spec, "min")) ?? DateTimeOffset.UnixEpoch;
                var max = ParseTime(Str(spec, "max")) ?? min.AddYears(2);
                if (max < min) (min, max) = (max, min);
                var span = (long)(max - min).TotalSeconds;
                var seconds = min.AddSeconds(span <= 0 ? 0 : (long)(next() % ((ulong)span + 1)));
                // MySQL DATETIME 不接受 ISO 的 T/Z 分隔符；该格式同时被 MySQL 与 PostgreSQL timestamp 接受
                return seconds.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            case "text":
            {
                var maxLength = (int)Math.Clamp(Int(spec, "maxLength") ?? 120, 4, 400);
                var words = new[] { "lorem", "ipsum", "order", "fast", "slow", "paid", "pending", "alpha", "beta", "gamma", "delta", "note", "sample", "data" };
                var count = Math.Max(1, (int)(next() % 4) + 2);
                var sb = new StringBuilder();
                for (var i = 0; i < count && sb.Length < maxLength; i++)
                {
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(words[(int)(next() % (ulong)words.Length)]);
                }
                var text = sb.ToString();
                return text.Length <= maxLength ? text : text[..maxLength];
            }
            case "bool":
            {
                var percent = Int(spec, "truePercent") ?? 50;
                return (int)(next() % 100) < percent;
            }
            default:
                throw new InvalidOperationException($"不支持的数据生成列类型：{type}");
        }
    }

    private static string RenderStringPattern(string pattern, int rowNumber, Func<ulong> next)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < pattern.Length)
        {
            var open = pattern.IndexOf('{', i);
            if (open < 0)
            {
                sb.Append(pattern, i, pattern.Length - i);
                break;
            }
            sb.Append(pattern, i, open - i);
            var close = pattern.IndexOf('}', open);
            if (close < 0) throw new InvalidOperationException($"pattern 占位符缺少右括号：{pattern}");
            var token = pattern[(open + 1)..close];
            var parts = token.Split(':');
            switch (parts[0])
            {
                case "n":
                    var width = parts.Length > 1 && int.TryParse(parts[1], out var w) ? w : 0;
                    sb.Append(rowNumber.ToString(width == 0 ? "D" : $"D{width}", CultureInfo.InvariantCulture));
                    break;
                case "rand":
                    var charset = parts.Length > 1 ? parts[1] : "alnum";
                    var len = parts.Length > 2 && int.TryParse(parts[2], out var l) ? l : 6;
                    var chars = charset switch
                    {
                        "num" => "0123456789",
                        "lower" => "abcdefghijklmnopqrstuvwxyz",
                        "upper" => "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
                        "hex" => "0123456789abcdef",
                        _ => "abcdefghijklmnopqrstuvwxyz0123456789",
                    };
                    for (var k = 0; k < len; k++) sb.Append(chars[(int)(next() % (ulong)chars.Length)]);
                    break;
                default:
                    throw new InvalidOperationException($"未知的 pattern 占位符：{{{token}}}");
            }
            i = close + 1;
        }
        return sb.ToString();
    }

    private static DateTimeOffset? ParseTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (long.TryParse(value, out var unix)) return DateTimeOffset.FromUnixTimeSeconds(unix);
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }

    private static decimal TrimDecimal(decimal value) => value / 1.000000000000000000000000000000000m;
    private static string ValueKey(object value) => TryDecimal(value, out var d) ? d.ToString("0.####################", CultureInfo.InvariantCulture) : value.ToString() ?? "";

    private static bool TryDecimal(object? value, out decimal number)
    {
        switch (value)
        {
            case decimal d:
                number = d;
                return true;
            case int i:
                number = i;
                return true;
            case long l:
                number = l;
                return true;
            case short s:
                number = s;
                return true;
            case double dbl when !double.IsNaN(dbl) && !double.IsInfinity(dbl):
                number = (decimal)dbl;
                return true;
            case bool b:
                number = b ? 1 : 0;
                return true;
            default:
                number = 0;
                return false;
        }
    }

    private static double ReadDouble(JsonNode? node)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<decimal>(out var m)) return (double)m;
            if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        }
        return 1.0;
    }

    private static string? Str(JsonObject obj, string name) =>
        obj[name]?.GetValue<string>();

    private static long? Int(JsonObject obj, string name)
    {
        var node = obj[name];
        if (node is null) return null;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<string>(out var s) && long.TryParse(s, out var parsed)) return parsed;
        }
        return null;
    }

    private static decimal? Num(JsonObject obj, string name)
    {
        var node = obj[name];
        if (node is null) return null;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<decimal>(out var d)) return d;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<double>(out var dbl)) return (decimal)dbl;
            if (v.TryGetValue<string>(out var s) && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        }
        return null;
    }

    private static bool? Bool(JsonObject obj, string name)
    {
        var node = obj[name];
        if (node is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
        return null;
    }

    public static string QuoteIdentifier(string name, bool mysql) =>
        mysql ? "`" + name.Replace("`", "``") + "`" : "\"" + name.Replace("\"", "\"\"") + "\"";

    public static string ToSqlLiteral(object? value) => value switch
    {
        null => "NULL",
        bool b => b ? "TRUE" : "FALSE",
        int or long or short or byte => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        double dbl => dbl.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        _ => "'" + value.ToString()!.Replace("'", "''") + "'",
    };

    /// <summary>生成写入语句：TRUNCATE（可选）+ 批量多行 INSERT（MySQL 与 PG 通用语法）。</summary>
    public static IEnumerable<string> BuildWriteStatements(GeneratedDataset data, bool mysql, int batchSize = 200)
    {
        var qualified = data.Schema is null
            ? QuoteIdentifier(data.Table, mysql)
            : QuoteIdentifier(data.Schema, mysql) + "." + QuoteIdentifier(data.Table, mysql);
        if (data.TruncateFirst)
        {
            yield return $"TRUNCATE TABLE {qualified}";
        }
        var columnsPart = string.Join(", ", data.Columns.Select(c => QuoteIdentifier(c, mysql)));
        for (var offset = 0; offset < data.Rows.Count; offset += batchSize)
        {
            var chunk = data.Rows.Skip(offset).Take(batchSize).ToList();
            if (chunk.Count == 0) continue;
            var sb = new StringBuilder();
            sb.Append("INSERT INTO ").Append(qualified).Append(" (").Append(columnsPart).Append(") VALUES ");
            for (var i = 0; i < chunk.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('(').Append(string.Join(", ", chunk[i].Select(ToSqlLiteral))).Append(')');
            }
            yield return sb.ToString();
        }
    }
}
