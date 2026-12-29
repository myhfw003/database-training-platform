using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dtp.Shared.Tasks;

/// <summary>
/// 种子随机参数派生（04 §5.1）：rand(name, counter) = bigEndianUInt64(SHA-256(seed_be32 || UTF8(name) || ":" || decimal(counter))[0..8])。
/// 同一 seed、同一参数名得到同一取值；参数声明顺序不影响取值。
/// </summary>
public static class ParamDeriver
{
    private static readonly string[] NameWords =
    [
        "amber", "blue", "coral", "delta", "ember", "frost", "grove", "haven",
        "ivory", "jade", "kite", "lumen", "maple", "noble", "opal", "pine",
        "quartz", "river", "solar", "terra", "umber", "violet", "willow", "xenon",
        "yarrow", "zephyr", "anchor", "brisk", "cedar", "dusk", "echo", "flint",
    ];

    public static ulong Rand(uint seed, string name, int counter)
    {
        Span<byte> input = stackalloc byte[4 + Encoding.UTF8.GetByteCount(name) + 1 + 10];
        input[0] = (byte)(seed >> 24);
        input[1] = (byte)(seed >> 16);
        input[2] = (byte)(seed >> 8);
        input[3] = (byte)seed;
        var nameLen = Encoding.UTF8.GetBytes(name, input[4..]);
        var pos = 4 + nameLen;
        input[pos++] = (byte)':';
        var counterBytes = Encoding.ASCII.GetBytes(counter.ToString(CultureInfo.InvariantCulture));
        counterBytes.CopyTo(input[pos..]);
        var total = pos + counterBytes.Length;
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input[..total], hash);
        return ((ulong)hash[0] << 56) | ((ulong)hash[1] << 48) | ((ulong)hash[2] << 40) | ((ulong)hash[3] << 32)
               | ((ulong)hash[4] << 24) | ((ulong)hash[5] << 16) | ((ulong)hash[6] << 8) | hash[7];
    }

    /// <summary>按 manifest.params 声明派生全部参数，返回 jsonb 快照。</summary>
    public static JsonObject Derive(JsonElement manifest, uint seed)
    {
        var result = new JsonObject();
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("params", out var parameters)
            || parameters.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var p in parameters.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Object) continue;
            var name = GetString(p, "name");
            var type = GetString(p, "type");
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(type)) continue;

            try
            {
                result[name] = type switch
                {
                    "int" => DeriveInt(p, seed, name),
                    "choice" => DeriveChoice(p, seed, name),
                    "datetime" => DeriveDateTime(p, seed, name),
                    "string" => DeriveString(p, seed, name),
                    "name" => DeriveName(p, seed, name),
                    _ => null,
                };
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException)
            {
                // 声明不合法时跳过该参数（静态检查阶段会拒绝）
            }
        }
        return result;
    }

    public static long DeriveInt(JsonElement p, uint seed, string name)
    {
        var min = GetLong(p, "min") ?? 0;
        var max = GetLong(p, "max") ?? min;
        if (max < min) (min, max) = (max, min);
        var step = GetLong(p, "step") ?? 1;
        if (step <= 0) step = 1;
        var r = Rand(seed, name, 0);
        var span = (ulong)(max - min);
        var value = (ulong)min + (r % (span + 1)) / (ulong)step * (ulong)step;
        return (long)value;
    }

    public static string DeriveChoice(JsonElement p, uint seed, string name)
    {
        if (!p.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("choice 参数缺少 options");
        }
        var list = options.EnumerateArray().Select(o => o.ValueKind == JsonValueKind.String ? o.GetString()! : o.ToString()).ToList();
        if (list.Count == 0) throw new InvalidOperationException("choice 参数 options 为空");
        return list[(int)(Rand(seed, name, 0) % (ulong)list.Count)];
    }

    public static string DeriveDateTime(JsonElement p, uint seed, string name)
    {
        var min = GetLong(p, "min") ?? 0;
        var max = GetLong(p, "max") ?? min;
        if (max < min) (min, max) = (max, min);
        var r = Rand(seed, name, 0);
        var seconds = (long)((ulong)min + r % (ulong)(max - min + 1));
        return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    }

    public static string DeriveString(JsonElement p, uint seed, string name)
    {
        var length = (int)Math.Clamp(GetLong(p, "length") ?? 8, 1, 64);
        var charsetName = GetString(p, "charset") ?? "alnum";
        var charset = charsetName switch
        {
            "lower" => "abcdefghijklmnopqrstuvwxyz",
            "upper" => "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
            "hex" => "0123456789abcdef",
            _ => "abcdefghijklmnopqrstuvwxyz0123456789",
        };
        var sb = new StringBuilder(length);
        for (var i = 0; i < length; i++)
        {
            var r = Rand(seed, name, i);
            sb.Append(charset[(int)(r % (ulong)charset.Length)]);
        }
        return sb.ToString();
    }

    public static string DeriveName(JsonElement p, uint seed, string name)
    {
        var pattern = GetString(p, "pattern");
        var rLen = Rand(seed, name, 100);
        var length = 4 + (int)(rLen % 9); // 4–12
        var body = new StringBuilder(length);
        for (var i = 0; i < length; i++)
        {
            var r = Rand(seed, name, 200 + i);
            body.Append((char)('a' + (int)(r % 26)));
        }
        var word = NameWords[(int)(Rand(seed, name, 0) % (ulong)NameWords.Length)];
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return word + "_" + body;
        }
        var prefix = pattern.StartsWith("^", StringComparison.Ordinal) ? pattern[1..] : pattern;
        return prefix + "_" + word + "_" + body;
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? GetLong(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return null;
    }
}

/// <summary>文本占位符渲染（04 §5.2）：${param:}、${file:}、${truth:}（truth 仅允许出现在校验器期望值）。</summary>
public static class PlaceholderRenderer
{
    public static string Render(
        string template,
        IDictionary<string, JsonNode?>? parameters,
        IReadOnlyDictionary<string, string>? files = null,
        IDictionary<string, JsonNode?>? truth = null,
        bool allowTruth = false)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains("${", StringComparison.Ordinal))
        {
            return template;
        }

        var sb = new StringBuilder(template.Length + 16);
        var i = 0;
        while (i < template.Length)
        {
            var start = template.IndexOf("${", i, StringComparison.Ordinal);
            if (start < 0)
            {
                sb.Append(template, i, template.Length - i);
                break;
            }
            sb.Append(template, i, start - i);
            var end = template.IndexOf('}', start + 2);
            if (end < 0) throw new FormatException("占位符缺少右花括号");
            var token = template[(start + 2)..end];
            var colon = token.IndexOf(':');
            if (colon <= 0) throw new FormatException($"未知占位符：${{{token}}}");
            var kind = token[..colon];
            var key = token[(colon + 1)..];
            sb.Append(kind switch
            {
                "param" => RenderParam(parameters, key),
                "file" => RenderFile(files, key),
                "truth" => RenderTruth(truth, key, allowTruth),
                _ => throw new FormatException($"未知占位符类型：{kind}"),
            });
            i = end + 1;
        }
        return sb.ToString();
    }

    private static string RenderParam(IDictionary<string, JsonNode?>? parameters, string key)
    {
        if (parameters is null || !parameters.TryGetValue(key, out var value))
        {
            throw new FormatException($"未声明的参数：{key}");
        }
        return ToText(value);
    }

    private static string RenderFile(IReadOnlyDictionary<string, string>? files, string key)
    {
        if (files is null || !files.TryGetValue(key, out var content))
        {
            throw new FormatException($"引用文件不存在：{key}");
        }
        return content;
    }

    private static string RenderTruth(IDictionary<string, JsonNode?>? truth, string key, bool allowTruth)
    {
        if (!allowTruth) throw new FormatException("${truth:...} 只允许出现在校验器期望值字段中");
        if (truth is null || !truth.TryGetValue(key, out var value))
        {
            throw new FormatException($"真值键不存在：{key}");
        }
        return ToText(value);
    }

    public static string ToText(JsonNode? node)
    {
        if (node is null) return "";
        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var s)) return s;
            if (value.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (value.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<decimal>(out var d)) return d.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<double>(out var dbl)) return dbl.ToString("R", CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }
}
