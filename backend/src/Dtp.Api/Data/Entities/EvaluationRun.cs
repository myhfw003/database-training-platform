namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 evaluation_runs（每次判定的汇总；仅保留最近 200 条/尝试）</summary>
public sealed class EvaluationRun
{
    public long Id { get; set; }
    public long AttemptId { get; set; }
    public int Seq { get; set; }
    public EvalTrigger Trigger { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public int DurationMs { get; set; }
    public decimal CompletionAfter { get; set; }
    public int ChangedCount { get; set; }
    public bool Partial { get; set; }
    public string? Error { get; set; }
}
