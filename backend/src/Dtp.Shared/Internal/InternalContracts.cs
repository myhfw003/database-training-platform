using System.Text.Json;

namespace Dtp.Shared.Internal;

/// <summary>作业类型与优先级（03 §4.3 attempt_jobs）。</summary>
public static class JobTypes
{
    public const string Provision = "provision";
    public const string Evaluate = "evaluate";
    public const string Destroy = "destroy";
    public const string RebuildReplica = "rebuild_replica";

    public static int PriorityOf(string jobType) => jobType switch
    {
        Evaluate => 50,
        Provision => 100,
        Destroy => 200,
        _ => 100,
    };
}

/// <summary>Worker → API 内部事件（POST /internal/attempts/{id}/events）。</summary>
public sealed record AttemptEventRequest(
    string? ToStatus,
    string Actor,
    string Reason,
    JsonElement? Detail = null);

/// <summary>内部调用共享的密钥：HMAC（API↔Worker）与终端 ticket 签名（与 JWT 同一签名密钥）。</summary>
public sealed record InternalKeys(string HmacKey, string TicketSigningKey);
