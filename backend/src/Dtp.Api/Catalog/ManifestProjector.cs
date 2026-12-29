using System.Text.Json;

namespace Dtp.Api.Catalog;

/// <summary>
/// 任务包 manifest → 用户端详情的白名单投影（01 F-02-05、04 §9、06 §1.2）。
/// 只输出检查点的 id / title / weight / stage / 是否提供提示（hasHint），
/// 绝不输出 hint 文本、validator、expect、actual、truth、solution。
/// </summary>
public static class ManifestProjector
{
    public sealed record CheckpointView(string Id, string Title, decimal Weight, string? Stage, bool HasHint);
    public sealed record StageView(string Id, string Title);

    public static (List<CheckpointView> Checkpoints, List<StageView> Stages) Project(JsonElement manifest)
    {
        var checkpoints = new List<CheckpointView>();
        if (manifest.ValueKind == JsonValueKind.Object
            && manifest.TryGetProperty("checkpoints", out var cps)
            && cps.ValueKind == JsonValueKind.Array)
        {
            foreach (var cp in cps.EnumerateArray())
            {
                if (cp.ValueKind != JsonValueKind.Object) continue;
                var id = GetString(cp, "id");
                if (string.IsNullOrEmpty(id)) continue;
                var title = GetString(cp, "title") ?? id;
                var weight = cp.TryGetProperty("weight", out var w) && w.ValueKind == JsonValueKind.Number
                    ? w.GetDecimal()
                    : 0m;
                var stage = GetString(cp, "stage");
                var hasHint = cp.TryGetProperty("hint", out var h)
                              && h.ValueKind == JsonValueKind.String
                              && !string.IsNullOrWhiteSpace(h.GetString());
                checkpoints.Add(new CheckpointView(id, title, weight, stage, hasHint));
            }
        }

        var stages = new List<StageView>();
        if (manifest.ValueKind == JsonValueKind.Object
            && manifest.TryGetProperty("stages", out var st)
            && st.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in st.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object) continue;
                var id = GetString(s, "id");
                if (string.IsNullOrEmpty(id)) continue;
                stages.Add(new StageView(id, GetString(s, "title") ?? id));
            }
        }

        return (checkpoints, stages);
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
