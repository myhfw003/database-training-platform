using System.Text.Json;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Api.Realtime;
using Dtp.Shared.Internal;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Attempts;

/// <summary>
/// Worker → API 内部事件（02 §1.3、§11.1）：POST /internal/attempts/{id}/events，HMAC 签名，不暴露到 Nginx 公网路由。
/// </summary>
public static class InternalEventsEndpoints
{
    public static void MapInternalEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/internal/attempts/{id:long}/events", HandleEvent).AllowAnonymous();
    }

    private static async Task<IResult> HandleEvent(
        long id,
        HttpContext ctx,
        DtpDbContext db,
        InternalKeys keys,
        IRealtimeNotifier notifier,
        ILogger<Program> logger)
    {
        byte[] body;
        using (var ms = new MemoryStream())
        {
            await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
            body = ms.ToArray();
        }

        var timestamp = ctx.Request.Headers[InternalHmac.TimestampHeader].ToString();
        var signature = ctx.Request.Headers[InternalHmac.SignatureHeader].ToString();
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!InternalHmac.VerifySignature(keys.HmacKey, "POST", ctx.Request.Path, timestamp, nowUnix, body, signature))
        {
            return ApiResults.Unauthorized("invalid_signature", "内部请求签名无效");
        }

        AttemptEventRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<AttemptEventRequest>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            return ApiResults.BadRequest("invalid_request", "事件载荷无法解析");
        }
        if (req is null || string.IsNullOrWhiteSpace(req.ToStatus))
        {
            return ApiResults.BadRequest("invalid_request", "缺少 toStatus");
        }

        var attempt = await db.Attempts.FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null)
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }

        var now = DateTimeOffset.UtcNow;
        var to = req.ToStatus.Trim().ToLowerInvariant();

        if (to == "ready")
        {
            if (!AttemptStateMachine.CanBecomeReady(attempt.Status))
            {
                logger.LogInformation("ignore ready event for attempt {AttemptId} in status {Status}", id, attempt.Status);
                return Results.Json(new { applied = false, status = attempt.Status.ToString() });
            }
            var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
            var from = attempt.Status;
            attempt.Status = AttemptStatus.Ready;
            attempt.ProvisionedAt = now;
            attempt.DeadlineAt = now.AddSeconds(
                version is null ? 120 * 60 : ManifestSettings.DefaultIdleTimeoutSeconds(version));
            attempt.UpdatedAt = now;
            db.AttemptEvents.Add(new AttemptEvent
            {
                AttemptId = id,
                OccurredAt = now,
                FromStatus = from,
                ToStatus = AttemptStatus.Ready,
                Actor = string.IsNullOrWhiteSpace(req.Actor) ? "worker" : req.Actor,
                Reason = string.IsNullOrWhiteSpace(req.Reason) ? "provisioned" : req.Reason,
                Detail = ToDetail(req.Detail),
            });
            if (version is not null)
            {
                await InitializeCheckpointsAsync(db, attempt, version, now);
            }
            await db.SaveChangesAsync();
            await notifier.ToUserAsync(attempt.UserId, RealtimeEvents.AttemptReady, new
            {
                attemptId = id,
                status = "ready",
                deadlineAt = attempt.DeadlineAt,
            });
            return Results.Json(new { applied = true, status = "ready" });
        }

        if (to == "failed")
        {
            if (!AttemptStateMachine.CanProvisionFail(attempt.Status))
            {
                return Results.Json(new { applied = false, status = attempt.Status.ToString() });
            }
            var from = attempt.Status;
            attempt.Status = AttemptStatus.Failed;
            attempt.EndReason = "provision_failed";
            attempt.FinishedAt = now;
            attempt.GraceUntilAt = now.AddMinutes(10);
            attempt.UpdatedAt = now;
            attempt.DeadlineAt = now;
            var pending = await db.AttemptJobs
                .Where(j => j.AttemptId == id && j.JobType != JobType.Destroy && j.Status == JobStatus.Pending)
                .ToListAsync();
            foreach (var job in pending)
            {
                job.Status = JobStatus.Cancelled;
                job.FinishedAt = now;
            }
            db.AttemptEvents.Add(new AttemptEvent
            {
                AttemptId = id,
                OccurredAt = now,
                FromStatus = from,
                ToStatus = AttemptStatus.Failed,
                Actor = string.IsNullOrWhiteSpace(req.Actor) ? "worker" : req.Actor,
                Reason = string.IsNullOrWhiteSpace(req.Reason) ? "provision_failed" : req.Reason,
                Detail = ToDetail(req.Detail),
            });
            await db.SaveChangesAsync();
            await notifier.ToUserAsync(attempt.UserId, RealtimeEvents.AttemptFailed, new
            {
                attemptId = id,
                status = "failed",
                reason = attempt.EndReason,
            });
            return Results.Json(new { applied = true, status = "failed" });
        }

        if (to == "expired")
        {
            if (attempt.Status is not (AttemptStatus.Ready or AttemptStatus.Active))
            {
                return Results.Json(new { applied = false, status = attempt.Status.ToString() });
            }
            var from = attempt.Status;
            attempt.Status = AttemptStatus.Expired;
            attempt.EndReason = "idle_timeout";
            attempt.FinishedAt = now;
            attempt.GraceUntilAt = now.AddMinutes(10);
            attempt.DeadlineAt = now;
            attempt.UpdatedAt = now;
            var pending = await db.AttemptJobs
                .Where(j => j.AttemptId == id && j.Status == JobStatus.Pending && j.JobType == JobType.Evaluate)
                .ToListAsync();
            foreach (var job in pending)
            {
                job.Status = JobStatus.Cancelled;
                job.FinishedAt = now;
            }
            var hasDestroy = await db.AttemptJobs.AnyAsync(j =>
                j.AttemptId == id && j.JobType == JobType.Destroy && (j.Status == JobStatus.Pending || j.Status == JobStatus.Leased));
            if (!hasDestroy)
            {
                db.AttemptJobs.Add(AttemptJobs.CreateDestroy(id, now, "idle_timeout"));
            }
            db.AttemptEvents.Add(new AttemptEvent
            {
                AttemptId = id,
                OccurredAt = now,
                FromStatus = from,
                ToStatus = AttemptStatus.Expired,
                Actor = string.IsNullOrWhiteSpace(req.Actor) ? "reaper" : req.Actor,
                Reason = string.IsNullOrWhiteSpace(req.Reason) ? "idle_timeout" : req.Reason,
                Detail = ToDetail(req.Detail),
            });
            await db.SaveChangesAsync();
            await notifier.ToUserAsync(attempt.UserId, RealtimeEvents.AttemptExpired, new
            {
                attemptId = id,
                status = "expired",
                reason = attempt.EndReason,
            });
            return Results.Json(new { applied = true, status = "expired" });
        }

        return ApiResults.BadRequest("unsupported_event", "不支持的内部事件类型");
    }

    private static JsonDocument? ToDetail(JsonElement? detail) =>
        detail is { } d ? JsonDocument.Parse(d.GetRawText()) : null;

    /// <summary>03 §4.3：进入 ready 时按实验包检查点写入初始 unmet 行。</summary>
    private static async Task InitializeCheckpointsAsync(DtpDbContext db, Attempt attempt, TaskVersion version, DateTimeOffset now)
    {
        var existing = await db.CheckpointProgress.Where(c => c.AttemptId == attempt.Id).Select(c => c.CheckpointId).ToListAsync();
        var existingSet = existing.ToHashSet();
        var manifest = version.Manifest.RootElement;
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("checkpoints", out var cps)
            || cps.ValueKind != JsonValueKind.Array)
        {
            return;
        }
        var seq = 0;
        foreach (var cp in cps.EnumerateArray())
        {
            seq++;
            if (cp.ValueKind != JsonValueKind.Object) continue;
            var id = cp.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
            if (string.IsNullOrEmpty(id) || existingSet.Contains(id)) continue;
            var weight = cp.TryGetProperty("weight", out var wEl) && wEl.ValueKind == JsonValueKind.Number ? wEl.GetDecimal() : 0m;
            db.CheckpointProgress.Add(new CheckpointProgress
            {
                AttemptId = attempt.Id,
                CheckpointId = id,
                Seq = seq,
                Status = CheckStatus.Unmet,
                Weight = weight,
                HintUsed = false,
                Contribution = 0m,
                EvalSeq = 0,
                EvaluatedAt = now,
            });
        }
    }
}
