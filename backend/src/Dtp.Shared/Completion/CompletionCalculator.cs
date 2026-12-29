namespace Dtp.Shared.Completion;

/// <summary>06 §1：completion = round(100 × Σ(w_i × p_i × met_i) / W, 1)，p_i = 未看提示 1、看过 hintPenalty。</summary>
public static class CompletionCalculator
{
    public sealed record Checkpoint(float Weight, bool Met, bool HintUsed);

    public static decimal Compute(IEnumerable<Checkpoint> checkpoints, decimal hintPenalty)
    {
        var list = checkpoints as IReadOnlyCollection<Checkpoint> ?? checkpoints.ToList();
        var totalWeight = list.Sum(c => (decimal)c.Weight);
        if (totalWeight <= 0m) return 0m;
        var penalty = Math.Clamp(hintPenalty, 0m, 1m);
        decimal sum = 0m;
        foreach (var c in list)
        {
            if (!c.Met) continue;
            var p = c.HintUsed ? penalty : 1m;
            sum += (decimal)c.Weight * p;
        }
        var raw = 100m * sum / totalWeight;
        return Math.Round(raw, 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>单个检查点对完成度的贡献百分点（写入 checkpoint_progress.contribution）。</summary>
    public static decimal Contribution(decimal weight, decimal totalWeight, bool met, bool hintUsed, decimal hintPenalty)
    {
        if (!met || totalWeight <= 0m) return 0m;
        var p = hintUsed ? Math.Clamp(hintPenalty, 0m, 1m) : 1m;
        return Math.Round(100m * weight * p / totalWeight, 1, MidpointRounding.AwayFromZero);
    }
}
