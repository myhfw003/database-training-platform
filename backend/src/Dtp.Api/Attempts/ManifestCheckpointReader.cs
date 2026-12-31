using System.Text.Json;

namespace Dtp.Api.Attempts;

public sealed record ManifestCheckpoint(
    string Id,
    string Title,
    decimal Weight,
    string? Hint,
    string? Stage,
    CheckpointGuideContent? Guide = null,
    HintSet? Hints = null)
{
    /// <summary>分级提示集合（保证非空，兼容旧 hint 字段）。</summary>
    public HintSet EffectiveHints => Hints ?? new HintSet(null, Hint, null);
}

/// <summary>从 task_versions.manifest 读取检查点声明（内部使用：含提示文本；对用户返回前必须裁剪）。</summary>
public static class ManifestCheckpointReader
{
    public static List<ManifestCheckpoint> Read(JsonElement manifest)
    {
        var list = new List<ManifestCheckpoint>();
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("checkpoints", out var cps)
            || cps.ValueKind != JsonValueKind.Array)
        {
            return list;
        }
        foreach (var cp in cps.EnumerateArray())
        {
            if (cp.ValueKind != JsonValueKind.Object) continue;
            var id = Str(cp, "id");
            if (string.IsNullOrEmpty(id)) continue;
            var title = Str(cp, "title") ?? id;
            var weight = cp.TryGetProperty("weight", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetDecimal() : 0m;
            var hints = ManifestGuideReader.ReadHints(cp);
            list.Add(new ManifestCheckpoint(
                id,
                title,
                weight,
                hints.Primary,
                Str(cp, "stage"),
                ManifestGuideReader.ReadCheckpointGuide(cp),
                hints));
        }
        return list;
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
