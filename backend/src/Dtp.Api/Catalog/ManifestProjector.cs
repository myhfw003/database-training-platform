using System.Text.Json;
using Dtp.Api.Attempts;

namespace Dtp.Api.Catalog;

/// <summary>
/// 任务包 manifest → 用户端详情的白名单投影（01 F-02-05、04 §9、06 §1.2、04 §10）。
/// 只输出检查点的 id / title / weight / stage / 提示可用级别 / 分步引导（goal/how/points），
/// 绝不输出 hint 文本、validator、expect、actual、truth、solution；复盘内容仅走终态复盘接口。
/// </summary>
public static class ManifestProjector
{
    public sealed record CheckpointView(
        string Id,
        string Title,
        decimal Weight,
        string? Stage,
        bool HasHint,
        CheckpointGuideContent? Guide = null,
        bool HasDirectionHint = false,
        bool HasMethodHint = false,
        bool HasAnswerHint = false);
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
                var hints = ManifestGuideReader.ReadHints(cp);
                checkpoints.Add(new CheckpointView(
                    id,
                    title,
                    weight,
                    stage,
                    hints.HasAny,
                    ManifestGuideReader.ReadCheckpointGuide(cp),
                    hints.Direction is not null,
                    hints.Method is not null,
                    hints.Answer is not null));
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

    public static TaskGuideContent ProjectGuide(JsonElement manifest) => ManifestGuideReader.ReadTaskGuide(manifest);

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
