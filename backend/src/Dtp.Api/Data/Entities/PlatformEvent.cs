using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.4 platform_events（管理操作等平台级事件，仅追加）</summary>
public sealed class PlatformEvent
{
    public long Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public long? ActorUserId { get; set; }
    public string Action { get; set; } = "";
    public string? TargetType { get; set; }
    public string? TargetId { get; set; }
    public JsonDocument? Detail { get; set; }
}
