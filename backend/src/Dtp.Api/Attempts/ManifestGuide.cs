using System.Text.Json;

namespace Dtp.Api.Attempts;

/// <summary>任务级学习引导（04 §10）：背景、前置知识点、学习目标；enabled=false 时整份引导对用户隐藏。</summary>
public sealed record TaskGuideContent(bool Enabled, string? Background, string[] Prerequisites, string[] Goals)
{
    public static readonly TaskGuideContent Disabled = new(false, null, [], []);

    public bool HasContent => Background is not null || Prerequisites.Length > 0 || Goals.Length > 0;
}

/// <summary>检查点级分步引导：做什么（goal）/ 怎么做（how）/ 要点（points）。</summary>
public sealed record CheckpointGuideContent(string? Goal, string? How, string[] Points)
{
    public bool HasContent => Goal is not null || How is not null || Points.Length > 0;
}

/// <summary>分级提示：direction（方向，免费）/ method（方法）/ answer（参考答案）。</summary>
public sealed record HintSet(string? Direction, string? Method, string? Answer)
{
    public bool HasAny => Direction is not null || Method is not null || Answer is not null;
    public bool HasLevel(string level) => NormalizeLevel(level) switch
    {
        "direction" => Direction is not null,
        "method" => Method is not null,
        "answer" => Answer is not null,
        _ => false,
    };
    public string? ForLevel(string? level) => NormalizeLevel(level) switch
    {
        "direction" => Direction,
        "method" => Method,
        "answer" => Answer,
        _ => null,
    };
    /// <summary>首个可用提示（fallback 顺序 method → answer → direction）。</summary>
    public string? Primary => Method ?? Answer ?? Direction;

    public static string NormalizeLevel(string? level) => (level ?? "method").Trim().ToLowerInvariant() switch
    {
        "direction" => "direction",
        "answer" => "answer",
        _ => "method",
    };
}

/// <summary>完成后复盘（仅在尝试终态后返回）：知识点小结 / 参考答案要点 / 常见踩坑。</summary>
public sealed record TaskReviewContent(string? Summary, string? Reference, string[] Pitfalls)
{
    public bool HasContent => Summary is not null || Reference is not null || Pitfalls.Length > 0;
}

/// <summary>读取任务包 manifest 中的引导相关字段（04 §10）。</summary>
public static class ManifestGuideReader
{
    public static TaskGuideContent ReadTaskGuide(JsonElement manifest)
    {
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("guide", out var guide)
            || guide.ValueKind != JsonValueKind.Object)
        {
            return TaskGuideContent.Disabled;
        }
        var enabled = !(guide.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False);
        return new TaskGuideContent(
            enabled,
            Str(guide, "background"),
            Strings(guide, "prerequisites"),
            Strings(guide, "goals"));
    }

    public static TaskReviewContent? ReadReview(JsonElement manifest)
    {
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("guide", out var guide)
            || guide.ValueKind != JsonValueKind.Object
            || !guide.TryGetProperty("review", out var review)
            || review.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var content = new TaskReviewContent(
            Str(review, "summary"),
            Str(review, "reference"),
            Strings(review, "pitfalls"));
        return content.HasContent ? content : null;
    }

    public static CheckpointGuideContent? ReadCheckpointGuide(JsonElement checkpoint)
    {
        if (checkpoint.ValueKind != JsonValueKind.Object
            || !checkpoint.TryGetProperty("guide", out var guide)
            || guide.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var content = new CheckpointGuideContent(
            Str(guide, "goal"),
            Str(guide, "how"),
            Strings(guide, "points"));
        return content.HasContent ? content : null;
    }

    public static HintSet ReadHints(JsonElement checkpoint)
    {
        if (checkpoint.ValueKind != JsonValueKind.Object)
        {
            return new HintSet(null, null, null);
        }
        string? direction = null, method = null, answer = null;
        if (checkpoint.TryGetProperty("hints", out var hints) && hints.ValueKind == JsonValueKind.Object)
        {
            direction = Str(hints, "direction");
            method = Str(hints, "method");
            answer = Str(hints, "answer");
        }
        // 兼容旧字段：checkpoint.hint 视为“方法级提示”
        if (method is null && Str(checkpoint, "hint") is { } legacy)
        {
            method = legacy;
        }
        return new HintSet(direction, method, answer);
    }

    private static string? Str(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
        var s = v.GetString();
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private static string[] Strings(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return [];
        var list = new List<string>();
        foreach (var item in v.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
            {
                list.Add(item.GetString()!.Trim());
            }
        }
        return list.ToArray();
    }
}
