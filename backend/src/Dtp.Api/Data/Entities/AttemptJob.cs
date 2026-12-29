using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 attempt_jobs（PostgreSQL 兼任务队列，FOR UPDATE SKIP LOCKED + 租约心跳）</summary>
public sealed class AttemptJob
{
    public long Id { get; set; }
    public long AttemptId { get; set; }
    public Attempt? Attempt { get; set; }
    public JobType JobType { get; set; }
    public JsonDocument Payload { get; set; } = JsonDocument.Parse("{}");
    public JobStatus Status { get; set; }
    public short Priority { get; set; }
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public string? LeasedBy { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public DateTimeOffset AvailableAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? LastError { get; set; }
}
