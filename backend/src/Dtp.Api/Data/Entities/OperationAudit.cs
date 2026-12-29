namespace Dtp.Api.Data.Entities;

/// <summary>03 §4.4 operation_audit（仅追加）</summary>
public sealed class OperationAudit
{
    public long Id { get; set; }
    public long AttemptId { get; set; }
    public Guid? SessionId { get; set; }
    public int Seq { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public AuditSource Source { get; set; }
    public ContainerRole? Role { get; set; }
    public string Text { get; set; } = "";
    public int? ExitCode { get; set; }
    public int DurationMs { get; set; }
    public int? RowsAffected { get; set; }
    public bool Truncated { get; set; }
    public string? Error { get; set; }
}
