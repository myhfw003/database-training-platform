using System.Globalization;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Dtp.Shared;

/// <summary>
/// YAML → JsonNode（无类型标量按内容推断：整数/小数/布尔/空；带引号或块标量保持字符串）。
/// 任务包解析（API 静态检查）与数据生成器（Worker）共用，保证两侧对同一文件的解释一致。
/// </summary>
public static class YamlJson
{
    public static JsonNode? Parse(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        if (stream.Documents.Count == 0) return null;
        return ConvertNode(stream.Documents[0].RootNode);
    }

    private static JsonNode? ConvertNode(YamlNode node)
    {
        switch (node)
        {
            case YamlMappingNode map:
                var obj = new JsonObject();
                foreach (var entry in map.Children)
                {
                    var key = entry.Key is YamlScalarNode ks ? ks.Value ?? "" : entry.Key.ToString();
                    obj[key] = ConvertNode(entry.Value);
                }
                return obj;
            case YamlSequenceNode seq:
                var arr = new JsonArray();
                foreach (var item in seq.Children) arr.Add(ConvertNode(item));
                return arr;
            case YamlScalarNode scalar:
                return ConvertScalar(scalar);
            default:
                return null;
        }
    }

    private static JsonNode? ConvertScalar(YamlScalarNode scalar)
    {
        var value = scalar.Value;
        if (scalar.Style is ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted or ScalarStyle.Literal or ScalarStyle.Folded)
        {
            return value is null ? null : JsonValue.Create(value);
        }
        if (value is null) return null;
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return value.Length == 0 ? null : JsonValue.Create(value);
        if (trimmed is "null" or "Null" or "NULL" or "~") return null;
        if (bool.TryParse(trimmed, out var b)) return JsonValue.Create(b);
        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return JsonValue.Create(l);
        if (trimmed.Contains('.') || trimmed.Contains('e') || trimmed.Contains('E'))
        {
            if (decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var dec)) return JsonValue.Create(dec);
        }
        return JsonValue.Create(value);
    }
}
