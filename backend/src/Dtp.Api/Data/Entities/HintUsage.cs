namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 hint_usages（看过提示即折减，只扣一次）</summary>
public sealed class HintUsage
{
    public long AttemptId { get; set; }
    public string CheckpointId { get; set; } = "";
    public DateTimeOffset UsedAt { get; set; }
}
