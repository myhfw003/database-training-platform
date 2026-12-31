using System.Text.Json;
using Dtp.Api.Attempts;
using Dtp.Api.Auth;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Shared.Health;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Admin;

/// <summary>平台配置：持久化到 Storage:DataDir/admin/settings.json（重启后仍保留；生效范围见字段注释）。</summary>
public sealed class PlatformSettingsStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public PlatformSettingsStore(IConfiguration config)
    {
        var dataDir = config["Storage:DataDir"] ?? "/data/dtp";
        _path = Path.Combine(dataDir, "admin", "settings.json");
    }

    public PlatformSettingsFile Load()
    {
        lock (_gate)
        {
            try
            {
                if (File.Exists(_path))
                {
                    return JsonSerializer.Deserialize<PlatformSettingsFile>(File.ReadAllText(_path)) ?? new PlatformSettingsFile();
                }
            }
            catch (JsonException)
            {
                // 文件损坏时回退默认值
            }
            return new PlatformSettingsFile();
        }
    }

    public PlatformSettingsFile Save(PlatformSettingsFile settings)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            return settings;
        }
    }

    public sealed class PlatformSettingsFile
    {
        public bool AllowCustomCheck { get; set; }
        public int WorkerConcurrency { get; set; } = 12;
        public int RetentionMinutes { get; set; } = 180;
        /// <summary>公测默认开启：作者上传的实验包版本须经管理员审核后才能发布。</summary>
        public bool PackageReviewRequired { get; set; } = true;
        /// <summary>实验内分步引导与分级提示（04 §10）；任务包 guide.enabled=false 时对单个实验仍不显示。</summary>
        public bool StudyGuideEnabled { get; set; } = true;
        /// <summary>首次登录新手引导（平台怎么用）。</summary>
        public bool OnboardingEnabled { get; set; } = true;
        /// <summary>实验结束后复盘区（知识点小结 / 参考答案要点 / 常见踩坑）。</summary>
        public bool ReviewEnabled { get; set; } = true;
        /// <summary>全局活跃沙箱上限（provisioning+ready+active）；0 表示不限制。达到上限后新尝试保持 queued 排队，由 Worker 按空位放行。</summary>
        public int MaxActiveAttempts { get; set; } = 60;
        public DateTimeOffset? UpdatedAt { get; set; }
    }
}

/// <summary>管理员：平台配置、系统状态、全平台统计、下线实验包（09 A2–A4）。</summary>
public static class AdminOpsEndpoints
{
    public sealed record UpdateSettingsRequest(
        bool? AllowCustomCheck, int? WorkerConcurrency, int? RetentionMinutes, bool? PackageReviewRequired,
        bool? StudyGuideEnabled, bool? OnboardingEnabled, bool? ReviewEnabled, int? MaxActiveAttempts);

    public static void MapAdminOpsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin").RequireAuthorization("Admin");
        group.MapGet("/settings", GetSettings);
        group.MapPut("/settings", UpdateSettings);
        group.MapGet("/status", GetStatus);
        group.MapGet("/stats", GetStats);
        group.MapPost("/packages/{slug}/versions/{version}/unpublish", Unpublish);
        group.MapPost("/packages/{slug}/versions/{version}/approve", Approve);
    }

    private static IResult GetSettings(PlatformSettingsStore store, ImageWhitelist whitelist)
    {
        var s = store.Load();
        return Results.Json(new
        {
            allowCustomCheck = s.AllowCustomCheck,
            workerConcurrency = s.WorkerConcurrency,
            retentionMinutes = s.RetentionMinutes,
            packageReviewRequired = s.PackageReviewRequired,
            studyGuideEnabled = s.StudyGuideEnabled,
            onboardingEnabled = s.OnboardingEnabled,
            reviewEnabled = s.ReviewEnabled,
            maxActiveAttempts = s.MaxActiveAttempts,
            imageWhitelist = whitelist.Images,
            imageWhitelistReadonly = true,
            updatedAt = s.UpdatedAt,
        });
    }

    private static async Task<IResult> UpdateSettings(
        UpdateSettingsRequest req, HttpContext ctx, DtpDbContext db, PlatformSettingsStore store)
    {
        if (req.WorkerConcurrency is { } wc && (wc < 1 || wc > 20))
        {
            return ApiResults.BadRequest("invalid_request", "workerConcurrency 需在 1–20 之间");
        }
        if (req.RetentionMinutes is { } rm && (rm < 5 || rm > 1440))
        {
            return ApiResults.BadRequest("invalid_request", "retentionMinutes 需在 5–1440 之间");
        }
        var me = CurrentUser.Require(ctx);
        var s = store.Load();
        if (req.AllowCustomCheck is { } ac) s.AllowCustomCheck = ac;
        if (req.WorkerConcurrency is { } wc2) s.WorkerConcurrency = wc2;
        if (req.RetentionMinutes is { } rm2) s.RetentionMinutes = rm2;
        if (req.PackageReviewRequired is { } pr) s.PackageReviewRequired = pr;
        if (req.StudyGuideEnabled is { } sg) s.StudyGuideEnabled = sg;
        if (req.OnboardingEnabled is { } ob) s.OnboardingEnabled = ob;
        if (req.ReviewEnabled is { } rv) s.ReviewEnabled = rv;
        if (req.MaxActiveAttempts is { } ma)
        {
            if (ma is < 0 or > 500)
            {
                return ApiResults.BadRequest("invalid_max_active_attempts", "MaxActiveAttempts 需在 0–500 之间（0 表示不限制）");
            }
            s.MaxActiveAttempts = ma;
        }
        var now = DateTimeOffset.UtcNow;
        s.UpdatedAt = now;
        store.Save(s);
        db.PlatformEvents.Add(new PlatformEvent
        {
            OccurredAt = now,
            ActorUserId = me.Id,
            Action = "platform_settings_updated",
            TargetType = "platform_settings",
            Detail = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                s.AllowCustomCheck, s.WorkerConcurrency, s.RetentionMinutes, s.PackageReviewRequired,
                s.StudyGuideEnabled, s.OnboardingEnabled, s.ReviewEnabled, s.MaxActiveAttempts,
            })),
        });
        await db.SaveChangesAsync();
        return Results.Json(new
        {
            allowCustomCheck = s.AllowCustomCheck,
            workerConcurrency = s.WorkerConcurrency,
            retentionMinutes = s.RetentionMinutes,
            packageReviewRequired = s.PackageReviewRequired,
            studyGuideEnabled = s.StudyGuideEnabled,
            onboardingEnabled = s.OnboardingEnabled,
            reviewEnabled = s.ReviewEnabled,
            maxActiveAttempts = s.MaxActiveAttempts,
            updatedAt = s.UpdatedAt,
        });
    }

    private static async Task<IResult> Approve(
        string slug, string version, HttpContext ctx, DtpDbContext db)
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
        if (versionEntity.State != TaskState.Trial)
        {
            return ApiResults.Conflict("invalid_state", "只有试运行状态的版本可以审核");
        }
        if (versionEntity.TrialPassedAt is null)
        {
            return ApiResults.Conflict("trial_not_passed", "试运行尚未以 100% 完成度通过，不能审核通过");
        }
        if (versionEntity.ReviewedAt is null)
        {
            var now = DateTimeOffset.UtcNow;
            versionEntity.ReviewedAt = now;
            versionEntity.ReviewedBy = me.Id;
            db.PlatformEvents.Add(new PlatformEvent
            {
                OccurredAt = now,
                ActorUserId = me.Id,
                Action = "package.approve",
                TargetType = "task",
                TargetId = task.Id.ToString(),
                Detail = JsonSerializer.SerializeToDocument(new { slug, version }),
            });
            await db.SaveChangesAsync();
        }
        return Results.Json(new
        {
            taskSlug = slug,
            version,
            reviewedAt = versionEntity.ReviewedAt,
            reviewedBy = versionEntity.ReviewedBy,
        });
    }

    private static async Task<IResult> GetStatus(
        DtpDbContext db, IConfiguration config, IHttpClientFactory httpFactory)
    {
        var entries = new List<HealthEntry> { new("self", HealthEntry.Healthy) };
        try
        {
            entries.Add(await db.Database.CanConnectAsync()
                ? new("postgres", HealthEntry.Healthy)
                : new("postgres", HealthEntry.Unhealthy, "cannot connect"));
        }
        catch (Exception ex)
        {
            entries.Add(new("postgres", HealthEntry.Unhealthy, ex.GetBaseException().Message));
        }

        var workerBase = config["Worker:InternalBaseUrl"] ?? "http://worker:5101";
        try
        {
            var http = httpFactory.CreateClient("probe");
            using var resp = await http.GetAsync(workerBase.TrimEnd('/') + "/healthz");
            entries.Add((int)resp.StatusCode < 500
                ? new("worker", HealthEntry.Healthy, $"HTTP {(int)resp.StatusCode}")
                : new("worker", HealthEntry.Unhealthy, $"HTTP {(int)resp.StatusCode}"));
        }
        catch (Exception ex)
        {
            entries.Add(new("worker", HealthEntry.Unhealthy, ex.GetBaseException().Message));
        }

        var dataDir = config["Storage:DataDir"] ?? "/data/dtp";
        long totalBytes = 0, freeBytes = 0;
        decimal usedPercent = 0m;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dataDir));
            if (!string.IsNullOrEmpty(root))
            {
                var drive = new DriveInfo(root);
                totalBytes = drive.TotalSize;
                freeBytes = drive.AvailableFreeSpace;
                usedPercent = totalBytes > 0 ? Math.Round(100m * (totalBytes - freeBytes) / totalBytes, 1) : 0m;
            }
        }
        catch (Exception ex)
        {
            entries.Add(new("disk", HealthEntry.Unhealthy, ex.GetBaseException().Message));
        }
        if (usedPercent >= 95m)
        {
            entries.Add(new("disk", HealthEntry.Unhealthy, $"磁盘使用率 {usedPercent}%"));
        }
        else if (usedPercent > 0m)
        {
            entries.Add(new("disk", HealthEntry.Healthy, $"{usedPercent}%"));
        }

        var now = DateTimeOffset.UtcNow;
        var metrics = new
        {
            queueLength = await db.AttemptJobs.CountAsync(j => j.Status == JobStatus.Pending),
            activeAttempts = await db.Attempts.CountAsync(a =>
                a.Status == AttemptStatus.Queued || a.Status == AttemptStatus.Provisioning
                || a.Status == AttemptStatus.Ready || a.Status == AttemptStatus.Active),
            activeContainers = await db.AttemptContainers.CountAsync(c => c.RemovedAt == null),
            diskUsedPercent = usedPercent,
            diskFreeBytes = freeBytes,
            checkedAt = now,
        };
        return Results.Json(new
        {
            status = HealthReport.AggregateStatus(entries).ToString().ToLowerInvariant(),
            components = entries.Select(e => new { name = e.Name, status = e.Status.ToString().ToLowerInvariant(), detail = e.Detail }),
            metrics,
        });
    }

    private static async Task<IResult> GetStats(DtpDbContext db)
    {
        var userCounts = await db.Users.GroupBy(_ => 1).Select(g => new
        {
            total = g.Count(),
            disabled = g.Count(u => u.DisabledAt != null),
            admin = g.Count(u => u.IsAdmin),
        }).FirstOrDefaultAsync() ?? new { total = 0, disabled = 0, admin = 0 };

        var taskCount = await db.Tasks.CountAsync();

        var versionStates = await db.TaskVersions.GroupBy(v => v.State)
            .Select(g => new { state = g.Key, count = g.Count() }).ToListAsync();

        var attemptStatuses = await db.Attempts.GroupBy(a => a.Status)
            .Select(g => new { status = g.Key, count = g.Count() }).ToListAsync();

        var completed = await db.Attempts
            .Where(a => !a.IsTrialRun && a.Status == AttemptStatus.Completed)
            .Select(a => (double?)a.Completion).ToListAsync();
        var avgCompletion = completed.Count > 0 ? Math.Round(completed.Average(v => v ?? 0), 1) : 0d;

        var attemptsByScenario = await (
            from a in db.Attempts.AsNoTracking()
            join v in db.TaskVersions.AsNoTracking() on a.TaskVersionId equals v.Id
            join t in db.Tasks.AsNoTracking() on v.TaskId equals t.Id
            join s in db.Scenarios.AsNoTracking() on t.ScenarioId equals s.Id
            where !a.IsTrialRun && a.Status == AttemptStatus.Completed
            group a by new { s.Slug, s.Name } into g
            select new { scenario = g.Key.Slug, name = g.Key.Name, completed = g.Count() }
        ).ToListAsync();

        return Results.Json(new
        {
            users = userCounts,
            tasks = taskCount,
            packagesByState = versionStates.ToDictionary(
                x => x.state.ToString().ToLowerInvariant(), x => x.count),
            attemptsByStatus = attemptStatuses.ToDictionary(
                x => x.status.ToString().ToLowerInvariant(), x => x.count),
            avgCompletionOfCompleted = avgCompletion,
            completedByScenario = attemptsByScenario,
        });
    }

    private static async Task<IResult> Unpublish(
        string slug, string version, HttpContext ctx, DtpDbContext db)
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
        if (versionEntity.State != TaskState.Published)
        {
            return ApiResults.Conflict("invalid_state", "只有已发布版本可以下线");
        }
        var now = DateTimeOffset.UtcNow;
        versionEntity.State = TaskState.Deprecated;
        versionEntity.ArchivedAt = now;
        if (task.ActiveVersionId == versionEntity.Id)
        {
            var fallback = await db.TaskVersions
                .Where(v => v.TaskId == task.Id && v.Id != versionEntity.Id && v.State == TaskState.Published)
                .OrderByDescending(v => v.PublishedAt)
                .FirstOrDefaultAsync();
            task.ActiveVersionId = fallback?.Id;
        }
        task.UpdatedAt = now;
        db.PlatformEvents.Add(new PlatformEvent
        {
            OccurredAt = now,
            ActorUserId = me.Id,
            Action = "package_unpublish",
            TargetType = "task_version",
            TargetId = versionEntity.Id.ToString(),
            Detail = JsonDocument.Parse(JsonSerializer.Serialize(new { slug, version })),
        });
        await db.SaveChangesAsync();
        return Results.Json(new { slug, version, state = "deprecated" });
    }
}

/// <summary>发布者：我的实验包、试运行状态与统计（09 P1、F-02-06）。</summary>
public static class PublishingQueryEndpoints
{
    public static void MapPublishingQueryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1").RequireAuthorization();
        group.MapGet("/packages", ListMyPackages);
        group.MapGet("/packages/{slug}/versions/{version}/trial", GetTrialStatus);
        group.MapGet("/me/stats", GetMyStats);
    }

    private static async Task<IResult> ListMyPackages(HttpContext ctx, DtpDbContext db, PlatformSettingsStore settingsStore)
    {
        var me = CurrentUser.Require(ctx);
        var reviewRequired = settingsStore.Load().PackageReviewRequired;
        var tasks = await db.Tasks.AsNoTracking()
            .Where(t => me.IsAdmin || t.AuthorUserId == me.Id)
            .Include(t => t.Scenario)
            .OrderByDescending(t => t.UpdatedAt)
            .ToListAsync();
        var taskIds = tasks.Select(t => t.Id).ToList();
        var versions = await db.TaskVersions.AsNoTracking()
            .Where(v => taskIds.Contains(v.TaskId))
            .OrderByDescending(v => v.Id)
            .ToListAsync();
        var versionIds = versions.Select(v => v.Id).ToList();
        var trialAttempts = await db.Attempts.AsNoTracking()
            .Where(a => versionIds.Contains(a.TaskVersionId) && a.IsTrialRun && a.UserId == me.Id)
            .Select(a => new { a.Id, a.TaskVersionId, a.Status, a.Completion, a.CreatedAt, a.UpdatedAt })
            .OrderByDescending(a => a.Id)
            .ToListAsync();
        var latestTrial = trialAttempts.GroupBy(a => a.TaskVersionId)
            .ToDictionary(g => g.Key, g => g.First());

        return Results.Json(tasks.Select(t => new
        {
            slug = t.Slug,
            scenario = new { slug = t.Scenario?.Slug, name = t.Scenario?.Name },
            activeVersionId = t.ActiveVersionId,
            updatedAt = t.UpdatedAt,
            versions = versions.Where(v => v.TaskId == t.Id).Select(v => new
            {
                version = v.Version,
                title = v.Title,
                state = v.State.ToString().ToLowerInvariant(),
                checkpointCount = v.CheckpointCount,
                trialPassedAt = v.TrialPassedAt,
                reviewedAt = v.ReviewedAt,
                reviewedBy = v.ReviewedBy,
                reviewRequired,
                publishedAt = v.PublishedAt,
                archivedAt = v.ArchivedAt,
                trial = latestTrial.TryGetValue(v.Id, out var ta)
                    ? new { attemptId = ta.Id, status = ta.Status.ToString().ToLowerInvariant(), completion = ta.Completion, updatedAt = ta.UpdatedAt }
                    : null,
            }),
        }));
    }

    private static async Task<IResult> GetTrialStatus(string slug, string version, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var task = await db.Tasks.AsNoTracking().FirstOrDefaultAsync(t => t.Slug == slug);
        if (task is null || (task.AuthorUserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("package_not_found", "实验包不存在");
        }
        var versionEntity = await db.TaskVersions.AsNoTracking()
            .FirstOrDefaultAsync(v => v.TaskId == task.Id && v.Version == version);
        if (versionEntity is null)
        {
            return ApiResults.NotFound("package_not_found", "实验包版本不存在");
        }
        var attempt = await db.Attempts.AsNoTracking()
            .Where(a => a.TaskVersionId == versionEntity.Id && a.IsTrialRun)
            .OrderByDescending(a => a.Id)
            .FirstOrDefaultAsync();
        return Results.Json(new
        {
            state = versionEntity.State.ToString().ToLowerInvariant(),
            trialPassedAt = versionEntity.TrialPassedAt,
            attempt = attempt is null ? null : new
            {
                attemptId = attempt.Id,
                status = attempt.Status.ToString().ToLowerInvariant(),
                completion = attempt.Completion,
                endReason = attempt.EndReason,
                createdAt = attempt.CreatedAt,
                finishedAt = attempt.FinishedAt,
            },
        });
    }

    private static async Task<IResult> GetMyStats(HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var tasks = await db.Tasks.AsNoTracking()
            .Where(t => t.AuthorUserId == me.Id)
            .Include(t => t.Scenario)
            .OrderBy(t => t.Id)
            .ToListAsync();
        var taskIds = tasks.Select(t => t.Id).ToList();
        var versions = await db.TaskVersions.AsNoTracking()
            .Where(v => taskIds.Contains(v.TaskId))
            .ToListAsync();
        var versionIds = versions.Select(v => v.Id).ToList();
        var attempts = await db.Attempts.AsNoTracking()
            .Where(a => versionIds.Contains(a.TaskVersionId) && !a.IsTrialRun)
            .Select(a => new { a.Id, a.TaskVersionId, a.UserId, a.Status, a.Completion })
            .ToListAsync();
        var attemptIds = attempts.Select(a => a.Id).ToList();
        var checkpointRows = await db.CheckpointProgress.AsNoTracking()
            .Where(c => attemptIds.Contains(c.AttemptId))
            .Select(c => new { c.AttemptId, c.CheckpointId, c.Status })
            .ToListAsync();

        var result = new List<object>();
        foreach (var task in tasks)
        {
            var taskVersionIds = versions.Where(v => v.TaskId == task.Id).Select(v => v.Id).ToHashSet();
            var taskAttempts = attempts.Where(a => taskVersionIds.Contains(a.TaskVersionId)).ToList();
            var taskAttemptIds = taskAttempts.Select(a => a.Id).ToHashSet();
            var terminal = taskAttempts.Where(a => a.Status is AttemptStatus.Completed or AttemptStatus.Cancelled
                or AttemptStatus.Failed or AttemptStatus.Expired).ToList();
            var displayVersion = versions.FirstOrDefault(v => v.Id == task.ActiveVersionId)
                                  ?? versions.Where(v => v.TaskId == task.Id).OrderByDescending(v => v.Id).FirstOrDefault();

            var cps = new List<object>();
            if (displayVersion is not null && displayVersion.Manifest.RootElement.ValueKind == JsonValueKind.Object
                && displayVersion.Manifest.RootElement.TryGetProperty("checkpoints", out var cpArr)
                && cpArr.ValueKind == JsonValueKind.Array)
            {
                var rows = checkpointRows.Where(c => taskAttemptIds.Contains(c.AttemptId)).ToList();
                foreach (var cp in cpArr.EnumerateArray())
                {
                    if (cp.ValueKind != JsonValueKind.Object) continue;
                    var id = cp.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                    if (string.IsNullOrEmpty(id)) continue;
                    var title = cp.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? id : id;
                    var weight = cp.TryGetProperty("weight", out var wEl) && wEl.TryGetDecimal(out var w) ? (double)w : 0;
                    var cpRows = rows.Where(r => r.CheckpointId == id).ToList();
                    var met = cpRows.Count(r => r.Status == CheckStatus.Met);
                    cps.Add(new
                    {
                        id,
                        title,
                        weight,
                        attempts = cpRows.Count,
                        met,
                        rate = cpRows.Count > 0 ? Math.Round((double)met / cpRows.Count, 3) : 0d,
                    });
                }
            }

            result.Add(new
            {
                slug = task.Slug,
                title = displayVersion?.Title ?? task.Slug,
                scenario = task.Scenario?.Slug,
                attempts = taskAttempts.Count,
                completed = taskAttempts.Count(a => a.Status == AttemptStatus.Completed),
                completedUsers = taskAttempts.Where(a => a.Status == AttemptStatus.Completed).Select(a => a.UserId).Distinct().Count(),
                avgCompletion = terminal.Count > 0 ? Math.Round((double)terminal.Average(a => a.Completion), 1) : 0d,
                checkpoints = cps,
            });
        }
        return Results.Json(new { tasks = result });
    }
}
