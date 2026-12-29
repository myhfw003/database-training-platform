using System.Security.Cryptography;
using System.Text.Json;
using Dtp.Api.Admin;
using Dtp.Api.Attempts;
using Dtp.Api.Auth;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Shared.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Packages;

/// <summary>
/// 实验包生命周期（01 F-06、04 §3、08 M3）：上传+静态检查 → 试运行（固定种子 0）→ 发布；任何注册用户可发布自己的实验包。
/// </summary>
public static class PackageEndpoints
{
    public static void MapPackageEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/packages");
        group.MapPost("", Upload);
        group.MapPost("/{slug}/versions/{version}/trial-run", StartTrialRun);
        group.MapPost("/{slug}/versions/{version}/publish", Publish);
        group.MapGet("/{slug}/versions", ListVersions);
    }

    private static async Task<IResult> Upload(
        HttpContext ctx, DtpDbContext db, ImageWhitelist whitelist, PackageStorage storage, ILogger<Program> logger)
    {
        var me = CurrentUser.Require(ctx);
        if (!ctx.Request.HasFormContentType)
        {
            return ApiResults.BadRequest("invalid_request", "需要 multipart/form-data 上传");
        }
        IFormCollection form;
        try
        {
            form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        }
        catch (Exception ex)
        {
            return ApiResults.BadRequest("invalid_request", $"表单读取失败：{ex.Message}");
        }
        var file = form.Files.GetFile("package") ?? form.Files.FirstOrDefault();
        if (file is null)
        {
            return ApiResults.BadRequest("invalid_request", "缺少 package 文件字段");
        }
        if (file.Length <= 0 || file.Length > PackageValidator.MaxZipBytes)
        {
            return ApiResults.BadRequest("package_too_large", "实验包需大于 0 且不超过 20 MB");
        }
        byte[] zipBytes;
        using (var ms = new MemoryStream())
        {
            await file.CopyToAsync(ms, ctx.RequestAborted);
            zipBytes = ms.ToArray();
        }

        var validation = PackageValidator.Validate(zipBytes, whitelist);
        if (!validation.Ok)
        {
            return Results.Json(new
            {
                errorCode = "package_invalid",
                message = "实验包校验失败",
                errors = validation.Errors,
            }, statusCode: StatusCodes.Status400BadRequest);
        }
        var slug = validation.TaskSlug!;
        var version = validation.Version!;
        var manifest = validation.Manifest!;
        var contentHash = PackageValidator.Sha256Hex(zipBytes);

        var now = DateTimeOffset.UtcNow;
        var task = await db.Tasks.Include(t => t.Versions).FirstOrDefaultAsync(t => t.Slug == slug);
        Scenario? scenario = null;
        if (task is null)
        {
            var scenarioSlug = form["scenario"].ToString().Trim();
            if (string.IsNullOrWhiteSpace(scenarioSlug))
            {
                return ApiResults.BadRequest("scenario_required", "新实验包需通过表单字段 scenario 指定所属场景");
            }
            scenario = await db.Scenarios.FirstOrDefaultAsync(s => s.Slug == scenarioSlug);
            if (scenario is null)
            {
                return ApiResults.BadRequest("invalid_scenario", $"场景不存在：{scenarioSlug}");
            }
            var maxSeq = await db.Tasks.Where(t => t.ScenarioId == scenario.Id).MaxAsync(t => (int?)t.Seq) ?? 0;
            task = new TrainingTask
            {
                Slug = slug,
                ScenarioId = scenario.Id,
                AuthorUserId = me.Id,
                Seq = maxSeq + 1,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Tasks.Add(task);
            await db.SaveChangesAsync();
        }
        else if (task.AuthorUserId != me.Id && !me.IsAdmin)
        {
            return ApiResults.Forbidden("not_task_author", "只能为自己的实验发布新版本");
        }

        var existing = task.Versions.FirstOrDefault(v => v.Version == version);
        if (existing is not null && existing.State is TaskState.Published or TaskState.Deprecated)
        {
            return ApiResults.Conflict("version_exists", $"版本 {version} 已发布或已下线，不能覆盖；请提升版本号");
        }
        var hashTaken = await db.TaskVersions.AnyAsync(v => v.ContentHash == contentHash && (existing == null || v.Id != existing.Id));
        if (hashTaken)
        {
            return ApiResults.Conflict("content_duplicate", "相同内容的任务包已被上传过，请修改内容或提升版本");
        }

        var dbEngine = (validation.Manifest!["db"] as System.Text.Json.Nodes.JsonObject)?["engine"]?.ToString() ?? "";
        var topology = validation.Manifest["topology"]?.ToString() ?? "";
        var title = validation.Manifest["title"]?.ToString() ?? slug;
        var summary = validation.Manifest["summary"]?.ToString() ?? "";
        var difficulty = (short)ToInt(validation.Manifest["difficulty"], 1);
        var estimatedMinutes = ToInt(validation.Manifest["estimatedMinutes"], 30);
        var tags = (validation.Manifest["tags"] as System.Text.Json.Nodes.JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToArray() ?? [];
        var knowledgePoints = (validation.Manifest["knowledgePoints"] as System.Text.Json.Nodes.JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToArray() ?? [];
        var checkpoints = validation.Manifest["checkpoints"] as System.Text.Json.Nodes.JsonArray ?? [];

        TaskVersion versionEntity;
        if (existing is not null)
        {
            versionEntity = existing;
            versionEntity.State = TaskState.Trial;
            versionEntity.SchemaVersion = 1;
            versionEntity.ContentHash = contentHash;
            versionEntity.PackageObjectKey = $"{slug}/{version}/package.zip";
            versionEntity.Title = title;
            versionEntity.Summary = summary;
            versionEntity.Difficulty = difficulty;
            versionEntity.EstimatedMinutes = estimatedMinutes;
            versionEntity.DbEngine = dbEngine;
            versionEntity.Topology = topology;
            versionEntity.Tags = tags;
            versionEntity.KnowledgePoints = knowledgePoints;
            versionEntity.Manifest = JsonDocument.Parse(validation.ManifestJson!);
            versionEntity.CheckpointCount = checkpoints.Count;
            versionEntity.TrialSeed = 0;
            versionEntity.TrialPassedAt = null;
            versionEntity.TrialResult = null;
            versionEntity.ReviewedAt = null;
            versionEntity.ReviewedBy = null;
        }
        else
        {
            versionEntity = new TaskVersion
            {
                TaskId = task.Id,
                Version = version,
                State = TaskState.Trial,
                SchemaVersion = 1,
                ContentHash = contentHash,
                PackageObjectKey = $"{slug}/{version}/package.zip",
                Title = title,
                Summary = summary,
                Difficulty = difficulty,
                EstimatedMinutes = estimatedMinutes,
                DbEngine = dbEngine,
                Topology = topology,
                Tags = tags,
                KnowledgePoints = knowledgePoints,
                Manifest = JsonDocument.Parse(validation.ManifestJson!),
                CheckpointCount = checkpoints.Count,
                TrialSeed = 0,
            };
            db.TaskVersions.Add(versionEntity);
        }
        await db.SaveChangesAsync();
        await storage.SaveAsync(slug, version, zipBytes, ctx.RequestAborted);
        logger.LogInformation("package uploaded {Slug} {Version} by {UserId}", slug, version, me.Id);

        return Results.Json(new
        {
            taskSlug = slug,
            version,
            state = "trial",
            nextStep = "调用 trial-run 启动试运行，完成度 100% 后发布",
        }, statusCode: StatusCodes.Status201Created);
    }

    private static int ToInt(System.Text.Json.Nodes.JsonNode? node, int fallback)
    {
        if (node is not System.Text.Json.Nodes.JsonValue v) return fallback;
        var text = v.ToJsonString();
        if (int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var i)) return i;
        if (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return (int)d;
        return fallback;
    }

    private static async Task<IResult> StartTrialRun(
        string slug, string version, HttpContext ctx, DtpDbContext db, ImageWhitelist whitelist)
    {
        var me = CurrentUser.Require(ctx);
        var task = await db.Tasks.FirstOrDefaultAsync(t => t.Slug == slug);
        var versionEntity = task is null
            ? null
            : await db.TaskVersions.FirstOrDefaultAsync(v => v.TaskId == task.Id && v.Version == version);
        if (task is null || versionEntity is null)
        {
            return ApiResults.NotFound("package_not_found", "实验包版本不存在");
        }
        if (task.AuthorUserId != me.Id && !me.IsAdmin)
        {
            return ApiResults.Forbidden("not_task_author", "只有作者或管理员可以试运行");
        }
        if (versionEntity.State != TaskState.Trial)
        {
            return ApiResults.Conflict("invalid_state", "只有试运行状态的版本可以发起试运行");
        }
        if (!ManifestSettings.IsSupportedTopology(versionEntity.Topology))
        {
            return ApiResults.BadRequest("topology_not_supported", "拓扑声明无效");
        }
        var manifest = versionEntity.Manifest.RootElement;
        var roleSpecs = ManifestSettings.RoleSpecs(manifest, versionEntity.Topology);
        if (roleSpecs.Length == 0
            || roleSpecs.Any(r => string.IsNullOrWhiteSpace(r.Image) || !whitelist.IsAllowed(r.Image)))
        {
            return ApiResults.BadRequest("image_not_allowed", "实验声明的数据库镜像不在平台白名单中");
        }

        var hasActive = await db.Attempts.AnyAsync(a =>
            a.UserId == me.Id && (a.Status == AttemptStatus.Queued || a.Status == AttemptStatus.Provisioning
                                  || a.Status == AttemptStatus.Ready || a.Status == AttemptStatus.Active));
        if (hasActive)
        {
            return ApiResults.Conflict("attempt_in_progress", "你有一个进行中的尝试，请先结束后再试运行");
        }

        var now = DateTimeOffset.UtcNow;
        var timeoutSeconds = ManifestSettings.DefaultIdleTimeoutSeconds(versionEntity);
        var attempt = new Attempt
        {
            UserId = me.Id,
            TaskVersionId = versionEntity.Id,
            Status = AttemptStatus.Queued,
            Seed = 0, // 试运行固定种子（04 §9、06 §3）
            DerivedParams = JsonDocument.Parse(ParamDeriver.Derive(manifest, 0).ToJsonString()),
            IsTrialRun = true,
            EvaluationDirty = false,
            Completion = 0m,
            DeadlineAt = now.AddSeconds(timeoutSeconds),
            HintPenalty = ManifestSettings.HintPenalty(manifest),
            QueuedAt = now,
            LastActivityAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await using var tx = await db.Database.BeginTransactionAsync();
        db.Attempts.Add(attempt);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync();
            return ApiResults.Conflict("attempt_in_progress", "你有一个进行中的尝试，请先结束后再试运行");
        }
        db.AttemptJobs.Add(AttemptJobs.CreateProvision(attempt.Id, now));
        db.AttemptEvents.Add(new AttemptEvent
        {
            AttemptId = attempt.Id,
            OccurredAt = now,
            FromStatus = null,
            ToStatus = AttemptStatus.Queued,
            Actor = "user",
            ActorUserId = me.Id,
            Reason = "trial_run_started",
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.Json(new { attemptId = attempt.Id, status = "queued", isTrialRun = true }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> Publish(
        string slug, string version, HttpContext ctx, DtpDbContext db, PlatformSettingsStore platformSettings)
    {
        var me = CurrentUser.Require(ctx);
        await using var tx = await db.Database.BeginTransactionAsync();
        var task = await db.Tasks.FirstOrDefaultAsync(t => t.Slug == slug);
        var versionEntity = task is null
            ? null
            : await db.TaskVersions.FirstOrDefaultAsync(v => v.TaskId == task.Id && v.Version == version);
        if (task is null || versionEntity is null)
        {
            return ApiResults.NotFound("package_not_found", "实验包版本不存在");
        }
        if (task.AuthorUserId != me.Id && !me.IsAdmin)
        {
            return ApiResults.Forbidden("not_task_author", "只有作者或管理员可以发布");
        }
        if (versionEntity.State != TaskState.Trial)
        {
            return ApiResults.Conflict("invalid_state", "只有试运行状态的版本可以发布");
        }
        if (versionEntity.TrialPassedAt is null)
        {
            return ApiResults.Conflict("trial_not_passed", "试运行尚未以 100% 完成度通过，不能发布");
        }
        if (platformSettings.Load().PackageReviewRequired && versionEntity.ReviewedAt is null)
        {
            return ApiResults.Conflict("review_required", "该版本尚未通过管理员审核，暂不能发布，请联系管理员在管理端审核");
        }

        var now = DateTimeOffset.UtcNow;
        if (task.ActiveVersionId is { } previousId && previousId != versionEntity.Id)
        {
            var previous = await db.TaskVersions.FirstOrDefaultAsync(v => v.Id == previousId);
            if (previous is not null && previous.State == TaskState.Published)
            {
                previous.State = TaskState.Deprecated;
                previous.ArchivedAt = now;
            }
        }
        versionEntity.State = TaskState.Published;
        versionEntity.PublishedBy = me.Id;
        versionEntity.PublishedAt = now;
        task.ActiveVersionId = versionEntity.Id;
        task.UpdatedAt = now;
        db.PlatformEvents.Add(new PlatformEvent
        {
            OccurredAt = now,
            ActorUserId = me.Id,
            Action = "package.publish",
            TargetType = "task",
            TargetId = task.Id.ToString(),
            Detail = JsonSerializer.SerializeToDocument(new { slug, version }),
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.Json(new { taskSlug = slug, version, state = "published" });
    }

    private static async Task<IResult> ListVersions(string slug, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var task = await db.Tasks.AsNoTracking().FirstOrDefaultAsync(t => t.Slug == slug);
        if (task is null)
        {
            return ApiResults.NotFound("task_not_found", "实验不存在");
        }
        if (task.AuthorUserId != me.Id && !me.IsAdmin)
        {
            return ApiResults.Forbidden("not_task_author", "只有作者或管理员可以查看版本列表");
        }
        var versions = await db.TaskVersions.AsNoTracking()
            .Where(v => v.TaskId == task.Id)
            .OrderByDescending(v => v.PublishedAt).ThenByDescending(v => v.Id)
            .Select(v => new
            {
                version = v.Version,
                state = v.State.ToString().ToLowerInvariant(),
                title = v.Title,
                trialPassedAt = v.TrialPassedAt,
                reviewedAt = v.ReviewedAt,
                reviewedBy = v.ReviewedBy,
                publishedAt = v.PublishedAt,
                archivedAt = v.ArchivedAt,
                checkpointCount = v.CheckpointCount,
            })
            .ToListAsync();
        return Results.Json(new { taskSlug = slug, activeVersion = task.ActiveVersionId, versions });
    }
}
