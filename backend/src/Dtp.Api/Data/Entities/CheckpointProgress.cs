using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 checkpoint_progress（实时检查点状态；M2 建表并在就绪时写入初始 unmet 行）</summary>
public sealed class CheckpointProgress
{
    public long AttemptId { get; set; }
    public string CheckpointId { get; set; } = "";
    public int Seq { get; set; }
    public CheckStatus Status { get; set; }
    public decimal Weight { get; set; }
    public bool HintUsed { get; set; }
    public decimal Contribution { get; set; }
    public JsonDocument? Actual { get; set; }
    public string? Detail { get; set; }
    public int DurationMs { get; set; }
    public bool Truncated { get; set; }
    public int EvalSeq { get; set; }
    public DateTimeOffset EvaluatedAt { get; set; }
}
