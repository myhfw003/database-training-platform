using System.Text.Json;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Realtime;
using Dtp.Shared.Internal;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Attempts;

/// <summary>Worker Evaluator → API 的进度推送入口（HMAC）：向该用户组推送 CompletionUpdated / AttemptCompleted。</summary>
public static class InternalProgressEndpoints
{
    public sealed record ChangedCheckpoint(string? CheckpointId, string? Status, bool? HintUsed);
    public sealed record ProgressPushRequest(decimal Completion, List<ChangedCheckpoint>? ChangedCheckpoints, bool Completed, string? Trigger);

    public static void MapInternalProgressEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/internal/attempts/{id:long}/progress", Handle).AllowAnonymous();
    }

    private static async Task<IResult> Handle(long id, HttpContext ctx, DtpDbContext db, InternalKeys keys, IRealtimeNotifier notifier)
    {
        byte[] body;
        using (var ms = new MemoryStream())
        {
            await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
            body = ms.ToArray();
        }
        var timestamp = ctx.Request.Headers[InternalHmac.TimestampHeader].ToString();
        var signature = ctx.Request.Headers[InternalHmac.SignatureHeader].ToString();
        if (!InternalHmac.VerifySignature(keys.HmacKey, "POST", ctx.Request.Path, timestamp, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), body, signature))
        {
            return ApiResults.Unauthorized("invalid_signature", "内部请求签名无效");
        }

        ProgressPushRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<ProgressPushRequest>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            return ApiResults.BadRequest("invalid_request", "进度载荷无法解析");
        }
        if (req is null) return ApiResults.BadRequest("invalid_request", "缺少进度载荷");

        var user = await db.Attempts.AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new { a.UserId, a.Status })
            .FirstOrDefaultAsync();
        if (user is null)
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }

        var trigger = string.IsNullOrWhiteSpace(req.Trigger) ? "operation" : req.Trigger;
        await notifier.ToUserAsync(user.UserId, RealtimeEvents.CompletionUpdated, new
        {
            attemptId = id,
            completion = req.Completion,
            changedCheckpoints = req.ChangedCheckpoints ?? [],
            completed = req.Completed,
            trigger,
        });
        if (req.Completed)
        {
            await notifier.ToUserAsync(user.UserId, RealtimeEvents.AttemptCompleted, new
            {
                attemptId = id,
                status = "completed",
                completion = req.Completion,
            });
        }
        return Results.Json(new { ok = true });
    }
}
