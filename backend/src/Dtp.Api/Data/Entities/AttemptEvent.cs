using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 attempt_events（状态迁移审计，只追加）</summary>
public sealed class AttemptEvent
{
    public long Id { get; set; }
    public long AttemptId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public AttemptStatus? FromStatus { get; set; }
    public AttemptStatus? ToStatus { get; set; }
    public string Actor { get; set; } = "";
    public long? ActorUserId { get; set; }
    public string Reason { get; set; } = "";
    public JsonDocument? Detail { get; set; }
}
