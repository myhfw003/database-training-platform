using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 attempts（M1 先建表以支撑“我的完成度”查询；生命周期在 M2 接入）</summary>
public sealed class Attempt
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public User? User { get; set; }
    public long TaskVersionId { get; set; }
    public TaskVersion? TaskVersion { get; set; }
    public AttemptStatus Status { get; set; }
    public long Seed { get; set; }
    public JsonDocument DerivedParams { get; set; } = JsonDocument.Parse("{}");
    public bool IsTrialRun { get; set; }
    public bool EvaluationDirty { get; set; }
    public decimal Completion { get; set; }
    public DateTimeOffset? CompletionUpdatedAt { get; set; }
    public DateTimeOffset DeadlineAt { get; set; }
    public DateTimeOffset? GraceUntilAt { get; set; }
    public decimal HintPenalty { get; set; } = 0.5m;
    public DateTimeOffset? QueuedAt { get; set; }
    public DateTimeOffset? ProvisionedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? EndReason { get; set; }
    public DateTimeOffset LastActivityAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
