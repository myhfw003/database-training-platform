using System.Text.Json.Nodes;
using Dtp.Api.Admin;
using Dtp.Api.Auth;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Api.Realtime;
using Dtp.Shared.Completion;
using Dtp.Shared.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Attempts;

/// <summary>实时进度、分级提示（折减完成度）、立即检查、完成后复盘（06 §1–§2、F-05、04 §10）。</summary>
public static class AttemptProgressEndpoints
{
    private const int ManualCheckWaitMs = 2000;

    public static void MapAttemptProgressEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/attempts");
        group.MapGet("/{id:long}/progress", GetProgress);
        group.MapPost("/{id:long}/hints/{checkpointId}", UseHint);
        group.MapPost("/{id:long}/check", ManualCheck);
        group.MapGet("/{id:long}/review", GetReview);
    }

    private static async Task<IResult> GetProgress(long id, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        return Results.Json(await BuildProgressAsync(db, attempt));
    }

    private static async Task<IResult> UseHint(
        long id, string checkpointId, string? level, HttpContext ctx, DtpDbContext db, IRealtimeNotifier notifier)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || attempt.UserId != me.Id)
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        if (!AttemptStateMachine.CanOperate(attempt.Status))
        {
            return ApiResults.Conflict("attempt_not_ready", "实验尚未就绪或已经结束");
        }

        var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
        if (version is null)
        {
            return ApiResults.Conflict("attempt_not_ready", "实验版本信息缺失");
        }

        var manifestCheckpoints = ManifestCheckpointReader.Read(version.Manifest.RootElement);
        var checkpoint = manifestCheckpoints.FirstOrDefault(c => c.Id == checkpointId);
        if (checkpoint is null || !checkpoint.EffectiveHints.HasAny)
        {
            return ApiResults.NotFound("hint_not_found", "该检查点没有提供提示");
        }

        var hints = checkpoint.EffectiveHints;
        var normalizedLevel = string.IsNullOrWhiteSpace(level)
            ? (hints.Method is not null ? "method" : hints.Answer is not null ? "answer" : "direction")
            : HintSet.NormalizeLevel(level);
        var hintText = hints.ForLevel(normalizedLevel);
        if (hintText is null)
        {
            return ApiResults.NotFound("hint_not_found", "该检查点没有提供该级别的提示");
        }

        var derived = ToJsonObject(attempt.DerivedParams);
        var renderedHint = PlaceholderRenderer.Render(hintText, derived);

        // 方向提示免费：不记提示使用、不折减完成度（04 §10）
        if (normalizedLevel == "direction")
        {
            var alreadyUsed = await db.HintUsages.AnyAsync(h => h.AttemptId == id && h.CheckpointId == checkpointId)
                              || await db.CheckpointProgress.AnyAsync(c => c.AttemptId == id && c.CheckpointId == checkpointId && c.HintUsed);
            return Results.Json(new
            {
                checkpointId,
                level = normalizedLevel,
                hint = renderedHint,
                hintUsed = alreadyUsed,
                penaltyApplied = false,
                hintPenalty = attempt.HintPenalty,
                completion = attempt.Completion,
            });
        }

        var now = DateTimeOffset.UtcNow;
        var already = await db.HintUsages.AnyAsync(h => h.AttemptId == id && h.CheckpointId == checkpointId);
        if (!already)
        {
            db.HintUsages.Add(new HintUsage { AttemptId = id, CheckpointId = checkpointId, UsedAt = now });
        }

        var progressRows = await db.CheckpointProgress.Where(c => c.AttemptId == id).ToListAsync();
        var row = progressRows.FirstOrDefault(c => c.CheckpointId == checkpointId);
        if (row is null)
        {
            // 极端情况下（初始化检查点失败）补一行 unmet
            row = new CheckpointProgress
            {
                AttemptId = id,
                CheckpointId = checkpointId,
                Seq = manifestCheckpoints.FindIndex(c => c.Id == checkpointId) + 1,
                Status = CheckStatus.Unmet,
                Weight = checkpoint.Weight,
                EvaluatedAt = now,
            };
            db.CheckpointProgress.Add(row);
            progressRows.Add(row);
        }
        var wasUsed = row.HintUsed;
        row.HintUsed = true;

        var completion = CompletionCalculator.Compute(
            progressRows.Select(r => new CompletionCalculator.Checkpoint((float)r.Weight, r.Status == CheckStatus.Met, r.HintUsed)),
            attempt.HintPenalty);
        attempt.Completion = completion;
        attempt.CompletionUpdatedAt = now;
        attempt.UpdatedAt = now;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // 并发重复提交同一提示：幂等返回
            db.ChangeTracker.Clear();
        }

        if (!already || !wasUsed)
        {
            await notifier.ToUserAsync(me.Id, RealtimeEvents.CompletionUpdated, new
            {
                attemptId = id,
                completion,
                changedCheckpoints = new[] { new { checkpointId, status = row.Status.ToString().ToLowerInvariant(), hintUsed = true } },
                completed = false,
                trigger = "hint",
            });
        }

        return Results.Json(new
        {
            checkpointId,
            level = normalizedLevel,
            hint = renderedHint,
            hintUsed = true,
            penaltyApplied = !already && !wasUsed,
            hintPenalty = attempt.HintPenalty,
            completion,
        });
    }

    private static async Task<IResult> ManualCheck(long id, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || attempt.UserId != me.Id)
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        if (!AttemptStateMachine.CanOperate(attempt.Status))
        {
            return ApiResults.Conflict("attempt_not_ready", "实验尚未就绪或已经结束");
        }

        var beforeRun = await db.EvaluationRuns.Where(r => r.AttemptId == id).MaxAsync(r => (int?)r.Seq) ?? 0;
        var beforeCompletionAt = attempt.CompletionUpdatedAt;

        await EvaluateQueue.EnqueueAsync(db, id, EvalTrigger.Manual, DateTimeOffset.UtcNow, ctx.RequestAborted);

        // 06 §2.4：手动检查同步等待本次判定结果（最多等 2 秒，超时返回当前值并提示稍后刷新）
        var waited = 0;
        var finished = false;
        while (waited < ManualCheckWaitMs)
        {
            await Task.Delay(100, ctx.RequestAborted);
            waited += 100;
            await db.Entry(attempt).ReloadAsync(ctx.RequestAborted);
            var latestRun = await db.EvaluationRuns.Where(r => r.AttemptId == id).MaxAsync(r => (int?)r.Seq) ?? 0;
            var dirty = await db.Attempts.AsNoTracking().Where(a => a.Id == id).Select(a => a.EvaluationDirty).FirstAsync(ctx.RequestAborted);
            if ((latestRun > beforeRun || attempt.CompletionUpdatedAt != beforeCompletionAt) && !dirty)
            {
                finished = true;
                break;
            }
            if (attempt.Status is AttemptStatus.Completed or AttemptStatus.Expired or AttemptStatus.Cancelled or AttemptStatus.Failed)
            {
                finished = true;
                break;
            }
        }

        return Results.Json(new
        {
            finished,
            progress = await BuildProgressAsync(db, attempt),
        });
    }

    private static async Task<IResult> GetReview(long id, HttpContext ctx, DtpDbContext db, PlatformSettingsStore settingsStore)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        if (attempt.Status is not (AttemptStatus.Completed or AttemptStatus.Failed or AttemptStatus.Expired or AttemptStatus.Cancelled))
        {
            return ApiResults.Conflict("attempt_not_finished", "实验结束后才能查看复盘");
        }
        if (!settingsStore.Load().ReviewEnabled)
        {
            return ApiResults.NotFound("review_disabled", "复盘功能未开启");
        }

        var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
        if (version is null)
        {
            return ApiResults.NotFound("version_not_found", "实验版本信息缺失");
        }
        var manifest = version.Manifest.RootElement;
        var taskGuide = ManifestGuideReader.ReadTaskGuide(manifest);
        var review = ManifestGuideReader.ReadReview(manifest);
        var decls = ManifestCheckpointReader.Read(manifest);
        var rows = await db.CheckpointProgress.AsNoTracking()
            .Where(c => c.AttemptId == id)
            .OrderBy(c => c.Seq)
            .ToListAsync();
        var used = (await db.HintUsages.AsNoTracking()
            .Where(h => h.AttemptId == id)
            .Select(h => h.CheckpointId)
            .ToListAsync()).ToHashSet();
        var derived = ToJsonObject(attempt.DerivedParams);

        var checkpoints = decls.Select(d =>
        {
            var row = rows.FirstOrDefault(r => r.CheckpointId == d.Id);
            return new
            {
                id = d.Id,
                title = d.Title,
                weight = d.Weight,
                status = (row?.Status ?? CheckStatus.Unmet).ToString().ToLowerInvariant(),
                hintUsed = (row?.HintUsed ?? false) || used.Contains(d.Id),
                guide = d.Guide is null
                    ? null
                    : new
                    {
                        goal = RenderOrNull(d.Guide.Goal, derived),
                        how = RenderOrNull(d.Guide.How, derived),
                        points = d.Guide.Points.Select(p => PlaceholderRenderer.Render(p, derived)).ToArray(),
                    },
            };
        });

        return Results.Json(new
        {
            attemptId = attempt.Id,
            status = attempt.Status.ToString().ToLowerInvariant(),
            completion = attempt.Completion,
            endReason = attempt.EndReason,
            knowledgePoints = version.KnowledgePoints,
            guideEnabled = taskGuide.Enabled,
            guide = new
            {
                enabled = taskGuide.Enabled,
                background = RenderOrNull(taskGuide.Background, derived),
                prerequisites = taskGuide.Prerequisites.Select(p => PlaceholderRenderer.Render(p, derived)).ToArray(),
                goals = taskGuide.Goals.Select(g => PlaceholderRenderer.Render(g, derived)).ToArray(),
            },
            review = review is null
                ? null
                : new
                {
                    summary = RenderOrNull(review.Summary, derived),
                    reference = RenderOrNull(review.Reference, derived),
                    pitfalls = review.Pitfalls.Select(p => PlaceholderRenderer.Render(p, derived)).ToArray(),
                },
            checkpoints,
        });
    }

    internal static async Task<object> BuildProgressAsync(DtpDbContext db, Attempt attempt)
    {
        var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
        var manifestCheckpoints = version is null
            ? new List<ManifestCheckpoint>()
            : ManifestCheckpointReader.Read(version.Manifest.RootElement);
        var byId = manifestCheckpoints.ToDictionary(c => c.Id, c => c);
        var taskGuide = version is null
            ? TaskGuideContent.Disabled
            : ManifestGuideReader.ReadTaskGuide(version.Manifest.RootElement);

        var rows = await db.CheckpointProgress.AsNoTracking()
            .Where(c => c.AttemptId == attempt.Id)
            .OrderBy(c => c.Seq)
            .ToListAsync();
        var usedIds = await db.HintUsages.AsNoTracking()
            .Where(h => h.AttemptId == attempt.Id)
            .Select(h => h.CheckpointId)
            .ToListAsync();
        var used = usedIds.ToHashSet();
        var derived = ToJsonObject(attempt.DerivedParams);

        object? GuideOf(ManifestCheckpoint? decl)
        {
            if (decl?.Guide is null) return null;
            return new
            {
                goal = RenderOrNull(decl.Guide.Goal, derived),
                how = RenderOrNull(decl.Guide.How, derived),
                points = decl.Guide.Points.Select(p => PlaceholderRenderer.Render(p, derived)).ToArray(),
            };
        }

        object HintLevelsOf(ManifestCheckpoint? decl)
        {
            var h = decl?.EffectiveHints ?? new HintSet(null, null, null);
            return new { direction = h.Direction is not null, method = h.Method is not null, answer = h.Answer is not null };
        }

        var checkpoints = new List<object>();
        var seen = new HashSet<string>();
        foreach (var row in rows)
        {
            seen.Add(row.CheckpointId);
            byId.TryGetValue(row.CheckpointId, out var decl);
            var hintUsed = row.HintUsed || used.Contains(row.CheckpointId);
            checkpoints.Add(new
            {
                id = row.CheckpointId,
                title = decl?.Title ?? row.CheckpointId,
                status = row.Status.ToString().ToLowerInvariant(),
                weight = row.Weight,
                contribution = row.Contribution,
                hintUsed,
                hasHint = decl?.Hint is not null,
                hintLevels = HintLevelsOf(decl),
                guide = GuideOf(decl),
                // 提示文本仅在用户已确认查看后返回（01 F-05-03）
                hint = hintUsed && decl?.Hint is not null ? PlaceholderRenderer.Render(decl.Hint, derived) : null,
            });
        }
        // 基线尚未写入（例如 ready 事件后极端情况）：补出未达成行
        foreach (var decl in manifestCheckpoints.Where(c => !seen.Contains(c.Id)))
        {
            var hintUsed = used.Contains(decl.Id);
            checkpoints.Add(new
            {
                id = decl.Id,
                title = decl.Title,
                status = "unmet",
                weight = decl.Weight,
                contribution = 0m,
                hintUsed,
                hasHint = decl.Hint is not null,
                hintLevels = HintLevelsOf(decl),
                guide = GuideOf(decl),
                hint = hintUsed && decl.Hint is not null ? PlaceholderRenderer.Render(decl.Hint, derived) : null,
            });
        }

        var latestRun = await db.EvaluationRuns.AsNoTracking()
            .Where(r => r.AttemptId == attempt.Id)
            .OrderByDescending(r => r.Seq)
            .Select(r => new { r.Seq, r.Trigger, r.FinishedAt, r.Partial, r.Error })
            .FirstOrDefaultAsync();

        return new
        {
            attemptId = attempt.Id,
            status = attempt.Status.ToString().ToLowerInvariant(),
            completion = attempt.Completion,
            hintPenalty = attempt.HintPenalty,
            completionUpdatedAt = attempt.CompletionUpdatedAt,
            deadlineAt = attempt.DeadlineAt,
            guide = new
            {
                enabled = taskGuide.Enabled,
                background = RenderOrNull(taskGuide.Background, derived),
                prerequisites = taskGuide.Prerequisites.Select(p => PlaceholderRenderer.Render(p, derived)).ToArray(),
                goals = taskGuide.Goals.Select(g => PlaceholderRenderer.Render(g, derived)).ToArray(),
            },
            checkpoints,
            lastEvaluation = latestRun is null
                ? null
                : new
                {
                    seq = latestRun.Seq,
                    trigger = latestRun.Trigger.ToString().ToLowerInvariant(),
                    finishedAt = latestRun.FinishedAt,
                    partial = latestRun.Partial,
                    error = latestRun.Error,
                },
        };
    }

    private static string? RenderOrNull(string? text, JsonObject derived) =>
        text is null ? null : PlaceholderRenderer.Render(text, derived);

    internal static JsonObject ToJsonObject(System.Text.Json.JsonDocument document)
    {
        try
        {
            return JsonNode.Parse(document.RootElement.GetRawText()) as JsonObject ?? new JsonObject();
        }
        catch (System.Text.Json.JsonException)
        {
            return new JsonObject();
        }
    }
}
