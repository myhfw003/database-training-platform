using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 er_models（ER 模型版本；M3 建表，M6 接入读写）</summary>
public sealed class ErModel
{
    public long Id { get; set; }
    public long AttemptId { get; set; }
    public int Version { get; set; }
    public JsonDocument Model { get; set; } = JsonDocument.Parse("{}");
    public bool IsFrozen { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
