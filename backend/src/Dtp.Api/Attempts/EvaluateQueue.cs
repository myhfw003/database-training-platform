using System.Text.Json;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Shared.Internal;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Attempts;

/// <summary>
/// evaluate 作业入队与合并（03 §4.3、06 §2.2）：
/// 已有 pending → 复用并提前 available_at（manual 优先）；正在执行（leased）→ 置 attempts.evaluation_dirty。
/// </summary>
public static class EvaluateQueue
{
    public static async Task EnqueueAsync(DtpDbContext db, long attemptId, EvalTrigger trigger, DateTimeOffset now, CancellationToken ct = default)
    {
        var active = await db.AttemptJobs
            .Where(j => j.AttemptId == attemptId && j.JobType == JobType.Evaluate
                        && (j.Status == JobStatus.Pending || j.Status == JobStatus.Leased))
            .FirstOrDefaultAsync(ct);

        if (active is null)
        {
            db.AttemptJobs.Add(new AttemptJob
            {
                AttemptId = attemptId,
                JobType = JobType.Evaluate,
                Payload = PayloadOf(trigger),
                Status = JobStatus.Pending,
                Priority = (short)JobTypes.PriorityOf(JobTypes.Evaluate),
                AttemptCount = 0,
                MaxAttempts = 3,
                AvailableAt = now,
                CreatedAt = now,
            });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // 并发插入撞上 ux_jobs_one_active：说明已有未完成作业，转为 dirty
                db.ChangeTracker.Clear();
                await MarkDirtyAsync(db, attemptId, ct);
            }
            return;
        }

        if (active.Status == JobStatus.Pending)
        {
            var existingTrigger = ReadTrigger(active.Payload);
            if (trigger == EvalTrigger.Manual && existingTrigger != EvalTrigger.Manual)
            {
                active.Payload = PayloadOf(EvalTrigger.Manual);
            }
            active.AvailableAt = now;
            await db.SaveChangesAsync(ct);
            return;
        }

        // 正在执行：标记 dirty，Evaluator 结束时复查并重跑
        await MarkDirtyAsync(db, attemptId, ct);
    }

    private static async Task MarkDirtyAsync(DtpDbContext db, long attemptId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE attempts SET evaluation_dirty = true, updated_at = now() WHERE id = {attemptId}", ct);
    }

    private static JsonDocument PayloadOf(EvalTrigger trigger) =>
        JsonDocument.Parse(JsonSerializer.Serialize(new { trigger = trigger.ToString().ToLowerInvariant() }));

    public static EvalTrigger ReadTrigger(JsonDocument payload)
    {
        if (payload.RootElement.ValueKind == JsonValueKind.Object
            && payload.RootElement.TryGetProperty("trigger", out var t)
            && t.ValueKind == JsonValueKind.String)
        {
            return t.GetString() switch
            {
                "initial" => EvalTrigger.Initial,
                "periodic" => EvalTrigger.Periodic,
                "manual" => EvalTrigger.Manual,
                _ => EvalTrigger.Operation,
            };
        }
        return EvalTrigger.Operation;
    }
}
