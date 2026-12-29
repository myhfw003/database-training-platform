using System.Text.Json;

namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 attempt_truth（数据生成器写入的真值；用户端永不返回）</summary>
public sealed class AttemptTruth
{
    public long AttemptId { get; set; }
    public JsonDocument Values { get; set; } = JsonDocument.Parse("{}");
    public DateTimeOffset CreatedAt { get; set; }
}
