namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.3 attempt_containers（不存数据库凭据明文；password_cipher 为 AES-GCM 密文，仅供 Worker 重启恢复会话）</summary>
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
    /// <summary>沙箱引擎：mysql / postgresql（Worker 重启后重建会话需要）</summary>
    public string? Engine { get; set; }
    /// <summary>沙箱数据库端口：3306 / 5432</summary>
    public int? Port { get; set; }
    /// <summary>沙箱超级用户口令密文（Internal:HmacKey 派生密钥 AES-256-GCM），明文只在 Worker 内存</summary>
    public string? PasswordCipher { get; set; }
}
