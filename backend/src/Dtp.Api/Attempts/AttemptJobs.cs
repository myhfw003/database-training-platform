using System.Text.Json;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Shared.Internal;

namespace Dtp.Api.Attempts;

public static class AttemptJobs
{
    public static AttemptJob CreateProvision(long attemptId, DateTimeOffset now) => new()
    {
        AttemptId = attemptId,
        JobType = JobType.Provision,
        Payload = JsonDocument.Parse("{}"),
        Status = JobStatus.Pending,
        Priority = (short)JobTypes.PriorityOf(JobTypes.Provision),
        AttemptCount = 0,
        MaxAttempts = 3,
        AvailableAt = now,
        CreatedAt = now,
    };

    public static AttemptJob CreateRebuildReplica(long attemptId, DateTimeOffset now) => new()
    {
        AttemptId = attemptId,
        JobType = JobType.RebuildReplica,
        Payload = JsonDocument.Parse("{}"),
        Status = JobStatus.Pending,
        Priority = (short)JobTypes.PriorityOf(JobTypes.RebuildReplica),
        AttemptCount = 0,
        MaxAttempts = 1,
        AvailableAt = now,
        CreatedAt = now,
    };

    public static AttemptJob CreateDestroy(long attemptId, DateTimeOffset now, string reason) => new()
    {
        AttemptId = attemptId,
        JobType = JobType.Destroy,
        Payload = JsonDocument.Parse(JsonSerializer.Serialize(new { reason })),
        Status = JobStatus.Pending,
        Priority = (short)JobTypes.PriorityOf(JobTypes.Destroy),
        AttemptCount = 0,
        MaxAttempts = 3,
        AvailableAt = now,
        CreatedAt = now,
    };
}
