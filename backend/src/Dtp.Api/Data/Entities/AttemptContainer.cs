namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 attempt_containers（不存数据库凭据）</summary>
public sealed class AttemptContainer
{
    public long AttemptId { get; set; }
    public ContainerRole Role { get; set; }
    public string ContainerName { get; set; } = "";
    public string ContainerId { get; set; } = "";
    public string NetworkName { get; set; } = "";
    public int? PublishedPort { get; set; }
    public string State { get; set; } = "created";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
}
