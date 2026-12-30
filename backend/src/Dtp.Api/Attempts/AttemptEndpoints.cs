using System.Security.Cryptography;
using System.Text.Json;
using Dtp.Api.Auth;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Api.Realtime;
using Dtp.Shared.Internal;
using Dtp.Shared.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Attempts;

public static class AttemptEndpoints
{
    private const int GracePeriodMinutes = 10;
    private const int MaxSqlBytes = 64 * 1024;
    private const int MaxListedFiles = 200;

    public sealed record CreateAttemptRequest(string? TaskSlug);
    public sealed record SqlRequest(string? Role, string? Sql);
    public sealed record TerminalTicketRequest(string? Role);

    public static void MapAttemptEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/attempts");
        group.MapGet("", ListMyAttempts);
        group.MapPost("", CreateAttempt);
        group.MapGet("/{id:long}", GetAttempt);
        group.MapPost("/{id:long}/end", EndAttempt);
        group.MapPost("/{id:long}/terminal-ticket", CreateTerminalTicket);
        group.MapPost("/{id:long}/sql", ExecuteSql);
        group.MapPost("/{id:long}/rebuild-replica", RebuildReplica);
        group.MapPost("/{id:long}/containers/{role}/{action}", ControlContainer);
        group.MapGet("/{id:long}/files", ListFiles);
        group.MapGet("/{id:long}/files/{**path}", DownloadFile);
    }

    private static async Task<IResult> CreateAttempt(
        CreateAttemptRequest req,
        HttpContext ctx,
        DtpDbContext db,
        ImageWhitelist whitelist,
        IRealtimeNotifier notifier)
    {
        _ = notifier;
        var me = CurrentUser.Require(ctx);
        if (string.IsNullOrWhiteSpace(req.TaskSlug))
        {
            return ApiResults.BadRequest("invalid_request", "缺少 taskSlug");
        }

        var task = await db.Tasks.AsNoTracking().FirstOrDefaultAsync(t => t.Slug == req.TaskSlug.Trim());
        if (task is null || task.ActiveVersionId is null)
        {
            return ApiResults.NotFound("task_not_found", "实验不存在或尚未发布");
        }
        var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v =>
            v.Id == task.ActiveVersionId && v.State == TaskState.Published);
        if (version is null)
        {
            return ApiResults.NotFound("task_not_found", "实验不存在或尚未发布");
        }

        if (!ManifestSettings.IsSupportedTopology(version.Topology))
        {
            return ApiResults.BadRequest("topology_not_supported", "实验的拓扑声明无效");
        }

        var manifest = version.Manifest.RootElement;
        var roleSpecs = ManifestSettings.RoleSpecs(manifest, version.Topology);
        if (roleSpecs.Length == 0
            || roleSpecs.Any(r => string.IsNullOrWhiteSpace(r.Image) || !whitelist.IsAllowed(r.Image)))
        {
            return ApiResults.BadRequest("image_not_allowed", "实验声明的数据库镜像不在平台白名单中");
        }

        // 应用层双查 + 部分唯一索引 ux_attempts_one_active 兜底（01 F-03-01、02 §6.1）
        var existingActive = await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == me.Id && !a.IsTrialRun
                        && (a.Status == AttemptStatus.Queued || a.Status == AttemptStatus.Provisioning
                            || a.Status == AttemptStatus.Ready || a.Status == AttemptStatus.Active))
            .Select(a => (long?)a.Id)
            .FirstOrDefaultAsync();
        if (existingActive is not null)
        {
            return ApiResults.Conflict("attempt_in_progress",
                $"你有一个进行中的实验（编号 {existingActive}），请先结束或取消后再开始新的实验");
        }

        var now = DateTimeOffset.UtcNow;
        var seed = (long)RandomNumberGenerator.GetInt32(int.MaxValue) * 2 + (long)RandomNumberGenerator.GetInt32(2);
        // 32 位无符号种子
        seed &= 0xFFFFFFFFL;
        var timeoutSeconds = ManifestSettings.DefaultIdleTimeoutSeconds(version);
        var derivedParams = ParamDeriver.Derive(manifest, (uint)seed);

        var attempt = new Attempt
        {
            UserId = me.Id,
            TaskVersionId = version.Id,
            Status = AttemptStatus.Queued,
            Seed = seed,
            DerivedParams = JsonDocument.Parse(derivedParams.ToJsonString()),
            IsTrialRun = false,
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
        await db.SaveChangesAsync();

        db.AttemptJobs.Add(AttemptJobs.CreateProvision(attempt.Id, now));
        db.AttemptEvents.Add(new AttemptEvent
        {
            AttemptId = attempt.Id,
            OccurredAt = now,
            FromStatus = null,
            ToStatus = AttemptStatus.Queued,
            Actor = "user",
            ActorUserId = me.Id,
            Reason = "started",
        });
        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync();
            return ApiResults.Conflict("attempt_in_progress", "你有一个进行中的实验，请先结束或取消后再开始新的实验");
        }

        var queuePosition = await ComputeQueuePositionAsync(db, attempt);
        return Results.Json(new
        {
            attemptId = attempt.Id,
            status = "queued",
            queuePosition,
            deadlineAt = attempt.DeadlineAt,
        }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ListMyAttempts(int? limit, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var take = Math.Clamp(limit ?? 50, 1, 200);
        var rows = await (
            from a in db.Attempts.AsNoTracking()
            join v in db.TaskVersions.AsNoTracking() on a.TaskVersionId equals v.Id
            join t in db.Tasks.AsNoTracking() on v.TaskId equals t.Id
            join s in db.Scenarios.AsNoTracking() on t.ScenarioId equals s.Id
            where a.UserId == me.Id && !a.IsTrialRun
            orderby a.CreatedAt descending, a.Id descending
            select new
            {
                a.Id, a.Status, a.Completion, a.CreatedAt, a.StartedAt, a.DeadlineAt, a.FinishedAt, a.EndReason,
                TaskSlug = t.Slug, Title = v.Title, ScenarioSlug = s.Slug, ScenarioName = s.Name,
            }
        ).Take(take).ToListAsync();
        return Results.Json(rows.Select(r => new
        {
            id = r.Id,
            status = r.Status.ToString().ToLowerInvariant(),
            completion = r.Completion,
            createdAt = r.CreatedAt,
            startedAt = r.StartedAt,
            deadlineAt = r.DeadlineAt,
            finishedAt = r.FinishedAt,
            endReason = r.EndReason,
            task = new { slug = r.TaskSlug, title = r.Title },
            scenario = new { slug = r.ScenarioSlug, name = r.ScenarioName },
        }));
    }

    private static async Task<IResult> GetAttempt(long id, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }

        var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
        var task = version is null
            ? null
            : await db.Tasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == version.TaskId);
        var scenario = task is null
            ? null
            : await db.Scenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == task.ScenarioId);

        var containers = await db.AttemptContainers.AsNoTracking()
            .Where(c => c.AttemptId == id)
            .OrderBy(c => c.Role)
            .Select(c => new { role = c.Role.ToString(), state = c.State })
            .ToListAsync();

        var queuePosition = attempt.Status == AttemptStatus.Queued
            ? await ComputeQueuePositionAsync(db, attempt)
            : (int?)null;

        return Results.Json(new
        {
            id = attempt.Id,
            status = attempt.Status.ToString().ToLowerInvariant(),
            completion = attempt.Completion,
            queuePosition,
            deadlineAt = attempt.DeadlineAt,
            createdAt = attempt.CreatedAt,
            startedAt = attempt.StartedAt,
            finishedAt = attempt.FinishedAt,
            endReason = attempt.EndReason,
            task = task is null || version is null
                ? null
                : new
                {
                    slug = task.Slug,
                    title = version.Title,
                    difficulty = version.Difficulty,
                    estimatedMinutes = version.EstimatedMinutes,
                    dbEngine = version.DbEngine,
                    topology = version.Topology,
                    scenario = scenario is null ? null : new { slug = scenario.Slug, name = scenario.Name },
                },
            containers,
        });
    }

    private static async Task<IResult> ControlContainer(
        long id, string role, string action, HttpContext ctx, DtpDbContext db, WorkerSqlClient worker)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        if (attempt.Status is not (AttemptStatus.Ready or AttemptStatus.Active))
        {
            return ApiResults.Conflict("attempt_not_running", "实验尚未就绪或已结束");
        }
        var normalized = action.ToLowerInvariant();
        if (normalized is not ("start" or "stop"))
        {
            return ApiResults.BadRequest("invalid_action", "action 只能是 start 或 stop");
        }
        var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
        var allowedRoles = ManifestSettings.RolesFor(version?.Topology ?? "");
        if (!allowedRoles.Contains(role))
        {
            return ApiResults.BadRequest("invalid_role", $"角色不属于当前拓扑：{role}");
        }
        var (status, body) = await worker.PostContainerControlAsync(id, role, normalized, ctx.RequestAborted);
        if (status is < 200 or >= 300)
        {
            return Results.Content(body, "application/json", System.Text.Encoding.UTF8, status);
        }
        return Results.Content(body, "application/json", System.Text.Encoding.UTF8);
    }

    private static async Task<IResult> RebuildReplica(long id, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        if (attempt.Status is not (AttemptStatus.Ready or AttemptStatus.Active))
        {
            return ApiResults.Conflict("attempt_not_running", "实验尚未就绪或已结束");
        }
        var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
        var topology = version?.Topology ?? "";
        if (topology is not ("mysql-replication" or "pg-replication"))
        {
            return ApiResults.BadRequest("rebuild_not_supported", "只有主从复制拓扑支持重建从库");
        }
        var hasPending = await db.AttemptJobs.AnyAsync(j =>
            j.AttemptId == id && j.JobType == JobType.RebuildReplica
            && (j.Status == JobStatus.Pending || j.Status == JobStatus.Leased));
        if (!hasPending)
        {
            db.AttemptJobs.Add(AttemptJobs.CreateRebuildReplica(id, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }
        return Results.Json(new { status = "queued" }, statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> EndAttempt(
        long id, HttpContext ctx, DtpDbContext db, IRealtimeNotifier notifier)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || attempt.UserId != me.Id)
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        if (!AttemptStateMachine.CanUserEnd(attempt.Status))
        {
            return attempt.Status == AttemptStatus.Provisioning
                ? ApiResults.Conflict("cannot_end_provisioning", "环境准备中，请稍候再结束")
                : ApiResults.Conflict("attempt_already_finished", "实验已结束");
        }

        var now = DateTimeOffset.UtcNow;
        var from = attempt.Status;
        attempt.Status = AttemptStatus.Cancelled;
        attempt.EndReason = from == AttemptStatus.Queued ? "cancelled" : "user_end";
        attempt.FinishedAt = now;
        attempt.GraceUntilAt = now.AddMinutes(GracePeriodMinutes);
        attempt.UpdatedAt = now;
        attempt.DeadlineAt = now;

        // 取消未开始的准备作业；已就绪/进行中的尝试入队销毁
        var pendingJobs = await db.AttemptJobs
            .Where(j => j.AttemptId == id && (j.Status == JobStatus.Pending || j.Status == JobStatus.Leased))
            .ToListAsync();
        foreach (var job in pendingJobs)
        {
            if (job.Status == JobStatus.Pending)
            {
                job.Status = JobStatus.Cancelled;
                job.FinishedAt = now;
            }
        }
        if (from != AttemptStatus.Queued && !pendingJobs.Any(j => j.JobType == JobType.Destroy && j.Status is JobStatus.Pending or JobStatus.Leased))
        {
            db.AttemptJobs.Add(AttemptJobs.CreateDestroy(id, now, "user_end"));
        }

        db.AttemptEvents.Add(new AttemptEvent
        {
            AttemptId = id,
            OccurredAt = now,
            FromStatus = from,
            ToStatus = AttemptStatus.Cancelled,
            Actor = "user",
            ActorUserId = me.Id,
            Reason = attempt.EndReason,
        });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // 与并发的销毁作业唯一索引冲突时忽略（作业已存在）
            db.ChangeTracker.Clear();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE attempts SET status = 'cancelled'::attempt_status, end_reason = {attempt.EndReason}, finished_at = {now}, grace_until_at = {now.AddMinutes(GracePeriodMinutes)}, updated_at = {now} WHERE id = {id}");
        }
        await notifier.ToUserAsync(me.Id, "QueuePositionChanged", new { attemptId = id, status = "cancelled" });
        return Results.Json(new { attemptId = id, status = "cancelled", endReason = attempt.EndReason });
    }

    private static async Task<IResult> CreateTerminalTicket(
        long id,
        TerminalTicketRequest req,
        HttpContext ctx,
        DtpDbContext db,
        TerminalTicketService tickets)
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
        var missingImage = false;
        _ = missingImage;
        var role = string.IsNullOrWhiteSpace(req.Role) ? "primary" : req.Role.Trim();
        if (!ManifestSettings.RolesFor(version.Topology).Contains(role))
        {
            return ApiResults.BadRequest("invalid_role", "角色不在该实验的拓扑声明中");
        }

        var now = DateTimeOffset.UtcNow;
        await ActivateIfReadyAsync(attempt, version, db, me.Id, "terminal_connect", now);
        var (ticket, expiresAt) = tickets.Issue(attempt.Id, me.Id, role, now);
        return Results.Json(new
        {
            ticket,
            expiresAt,
            role,
            wsPath = "/terminal/ws",
        });
    }

    private static async Task<IResult> ExecuteSql(
        long id,
        SqlRequest req,
        HttpContext ctx,
        DtpDbContext db,
        WorkerSqlClient worker,
        ILogger<Program> logger)
    {
        var me = CurrentUser.Require(ctx);
        var sql = req.Sql ?? "";
        if (string.IsNullOrWhiteSpace(sql))
        {
            return ApiResults.BadRequest("invalid_request", "SQL 不能为空");
        }
        if (System.Text.Encoding.UTF8.GetByteCount(sql) > MaxSqlBytes)
        {
            return ApiResults.BadRequest("sql_too_large", "单次 SQL 不能超过 64 KB");
        }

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
        var role = string.IsNullOrWhiteSpace(req.Role) ? "primary" : req.Role.Trim();
        if (!ManifestSettings.RolesFor(version.Topology).Contains(role))
        {
            return ApiResults.BadRequest("invalid_role", "角色不在该实验的拓扑声明中");
        }

        var now = DateTimeOffset.UtcNow;
        await ActivateIfReadyAsync(attempt, version, db, me.Id, "sql_execute", now);

        int statusCode;
        string body;
        try
        {
            (statusCode, body) = await worker.PostSqlExecAsync(attempt.Id, role, sql, me.Id, ctx.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "worker sql gateway unavailable for attempt {AttemptId}", id);
            return ApiResults.Error(StatusCodes.Status502BadGateway, "worker_unavailable", "SQL 执行服务暂不可用，请稍后重试");
        }

        attempt.LastActivityAt = DateTimeOffset.UtcNow;
        attempt.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        if (statusCode == StatusCodes.Status200OK)
        {
            await EvaluateQueue.EnqueueAsync(db, attempt.Id, EvalTrigger.Operation, DateTimeOffset.UtcNow, ctx.RequestAborted);
            return Results.Content(body, "application/json; charset=utf-8");
        }
        try
        {
            using var doc = JsonDocument.Parse(body);
            var message = doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                ? m.GetString()!
                : "SQL 执行服务返回错误";
            var code = doc.RootElement.TryGetProperty("errorCode", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString()!
                : "worker_error";
            return ApiResults.Error(statusCode, code, message);
        }
        catch (JsonException)
        {
            return ApiResults.Error(StatusCodes.Status502BadGateway, "worker_error", "SQL 执行服务返回了无法解析的响应");
        }
    }

    private static async Task<IResult> ListFiles(long id, HttpContext ctx, DtpDbContext db, IConfiguration config)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }

        var workspace = WorkspacePaths.WorkspaceOf(config, id);
        if (!Directory.Exists(workspace))
        {
            return Results.Json(Array.Empty<object>());
        }

        var root = Path.GetFullPath(workspace);
        var files = new List<object>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.StartsWith(".dtp/", StringComparison.Ordinal) || rel == ".dtp") continue;
            var info = new FileInfo(file);
            files.Add(new { path = rel, sizeBytes = info.Length, modifiedAt = info.LastWriteTimeUtc });
            if (files.Count >= MaxListedFiles) break;
        }
        return Results.Json(files);
    }

    private static async Task<IResult> DownloadFile(long id, string path, HttpContext ctx, DtpDbContext db, IConfiguration config)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }

        if (!WorkspacePaths.TryResolveInsideWorkspace(config, id, path, out var fullPath))
        {
            return ApiResults.BadRequest("invalid_path", "文件路径不合法");
        }
        if (!File.Exists(fullPath))
        {
            return ApiResults.NotFound("file_not_found", "文件不存在");
        }
        return Results.File(fullPath, "application/octet-stream", Path.GetFileName(fullPath));
    }

    private static async Task<int> ComputeQueuePositionAsync(DtpDbContext db, Attempt attempt)
    {
        // 排队位置：当前处于 queued/provisioning 且优先于本尝试的尝试数 + 1（按创建顺序）
        var ahead = await db.Attempts.AsNoTracking().CountAsync(a =>
            a.Id != attempt.Id
            && a.CreatedAt <= attempt.CreatedAt
            && (a.Status == AttemptStatus.Queued || a.Status == AttemptStatus.Provisioning));
        return ahead + 1;
    }

    private static async Task ActivateIfReadyAsync(
        Attempt attempt, TaskVersion version, DtpDbContext db, long userId, string reason, DateTimeOffset now)
    {
        if (attempt.Status != AttemptStatus.Ready)
        {
            return;
        }
        attempt.Status = AttemptStatus.Active;
        attempt.StartedAt ??= now;
        attempt.DeadlineAt = now.AddSeconds(ManifestSettings.DefaultIdleTimeoutSeconds(version));
        attempt.LastActivityAt = now;
        attempt.UpdatedAt = now;
        db.AttemptEvents.Add(new AttemptEvent
        {
            AttemptId = attempt.Id,
            OccurredAt = now,
            FromStatus = AttemptStatus.Ready,
            ToStatus = AttemptStatus.Active,
            Actor = "user",
            ActorUserId = userId,
            Reason = reason,
        });
        await db.SaveChangesAsync();
    }
}
