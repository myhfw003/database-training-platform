using Dtp.Api.Auth;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Catalog;

public static class CatalogEndpoints
{
    private static readonly AttemptStatus[] ActiveStatuses =
        [AttemptStatus.Queued, AttemptStatus.Provisioning, AttemptStatus.Ready, AttemptStatus.Active];

    public sealed record ScenarioRef(string Slug, string Name);
    public sealed record MyStatusDto(string State, decimal Completion);

    public static void MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1");

        group.MapGet("/scenarios", GetScenarios);
        group.MapGet("/tasks", GetTasks);
        group.MapGet("/tasks/{slug}", GetTaskDetail);
        group.MapGet("/cases", GetCases);
    }

    /// <summary>F-02-01：七个场景 + 每个场景的实验数 + 我的已完成数。</summary>
    private static async Task<IResult> GetScenarios(HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);

        var scenarios = await db.Scenarios.AsNoTracking().OrderBy(s => s.Seq).ToListAsync();
        var taskScenario = await db.Tasks.AsNoTracking()
            .Select(t => new { t.Id, t.ScenarioId, Published = t.ActiveVersionId != null })
            .ToListAsync();
        var publishedTaskIds = taskScenario.Where(t => t.Published).Select(t => t.Id).ToHashSet();
        var scenarioOfTask = taskScenario.ToDictionary(t => t.Id, t => t.ScenarioId);

        // 我已完成（存在 completed 尝试、非试运行）的 task
        var completedTaskIds = await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == me.Id && !a.IsTrialRun && a.Status == AttemptStatus.Completed)
            .Join(db.TaskVersions, a => a.TaskVersionId, v => v.Id, (a, v) => v.TaskId)
            .Distinct()
            .ToListAsync();

        var labCount = publishedTaskIds.GroupBy(id => scenarioOfTask[id]).ToDictionary(g => g.Key, g => g.Count());
        var completedCount = completedTaskIds
            .Where(scenarioOfTask.ContainsKey)
            .GroupBy(id => scenarioOfTask[id])
            .ToDictionary(g => g.Key, g => g.Count());

        var ordered = CatalogRules.OrderByInterests(scenarios, s => s.Slug, me.Interests);
        var result = ordered.Select(s => new
        {
            slug = s.Slug,
            name = s.Name,
            description = s.Description,
            seq = s.Seq,
            icon = s.Icon,
            labCount = labCount.GetValueOrDefault(s.Id, 0),
            myCompletedCount = completedCount.GetValueOrDefault(s.Id, 0),
        });
        return Results.Json(result);
    }

    /// <summary>F-02-03/04：已发布实验列表（含我的完成度），支持场景、引擎、难度、关键词筛选。</summary>
    private static async Task<IResult> GetTasks(
        string? scenario,
        string? engine,
        short? difficulty,
        string? q,
        HttpContext ctx,
        DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);

        var query =
            from t in db.Tasks.AsNoTracking()
            join v in db.TaskVersions.AsNoTracking() on t.ActiveVersionId equals v.Id
            join s in db.Scenarios.AsNoTracking() on t.ScenarioId equals s.Id
            where v.State == TaskState.Published
            select new { t.Id, t.Slug, t.Seq, t.ScenarioId, ScenarioSlug = s.Slug, ScenarioName = s.Name, Version = v };

        if (!string.IsNullOrWhiteSpace(scenario))
        {
            query = query.Where(x => x.ScenarioSlug == scenario);
        }
        if (!string.IsNullOrWhiteSpace(engine))
        {
            var e = engine.Trim().ToLower();
            query = query.Where(x => x.Version.DbEngine == e || x.Version.DbEngine == "both");
        }
        if (difficulty is >= 1 and <= 5)
        {
            query = query.Where(x => x.Version.Difficulty == difficulty);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = "%" + EscapeLike(q.Trim()) + "%";
            query = query.Where(x => EF.Functions.ILike(x.Version.Title, pattern, "\\")
                                     || EF.Functions.ILike(x.Version.Summary, pattern, "\\"));
        }

        var rows = await query
            .OrderBy(x => x.ScenarioId)
            .ThenBy(x => x.Version.DbEngine == "postgresql" ? 0 : x.Version.DbEngine == "both" ? 1 : 2)
            .ThenBy(x => x.Seq).ThenBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.Slug,
                x.ScenarioSlug,
                x.ScenarioName,
                x.Version.Title,
                x.Version.Summary,
                x.Version.Difficulty,
                x.Version.EstimatedMinutes,
                x.Version.DbEngine,
                x.Version.Topology,
                x.Version.Tags,
            })
            .ToListAsync();

        var myAttempts = await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == me.Id && !a.IsTrialRun)
            .Join(db.TaskVersions, a => a.TaskVersionId, v => v.Id, (a, v) => new
            {
                v.TaskId,
                Attempt = new MyAttempt(
                    a.Id,
                    a.Status == AttemptStatus.Completed,
                    ActiveStatuses.Contains(a.Status),
                    a.Completion),
            })
            .ToListAsync();

        var attemptsByTask = myAttempts.GroupBy(x => x.TaskId).ToDictionary(g => g.Key, g => g.Select(x => x.Attempt));

        var result = rows.Select(r =>
        {
            var (state, completion) = CatalogRules.MyStatus(attemptsByTask.GetValueOrDefault(r.Id) ?? []);
            return new
            {
                slug = r.Slug,
                title = r.Title,
                summary = r.Summary,
                difficulty = r.Difficulty,
                estimatedMinutes = r.EstimatedMinutes,
                dbEngine = r.DbEngine,
                topology = r.Topology,
                tags = r.Tags,
                scenario = new ScenarioRef(r.ScenarioSlug, r.ScenarioName),
                my = new MyStatusDto(state, completion),
            };
        });
        return Results.Json(result);
    }

    /// <summary>F-02-05：实验详情。只返回白名单字段，不含 solution/truth/validator/expect/actual/hint。</summary>
    private static async Task<IResult> GetTaskDetail(string slug, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);

        var row = await (
            from t in db.Tasks.AsNoTracking()
            join v in db.TaskVersions.AsNoTracking() on t.ActiveVersionId equals v.Id
            join s in db.Scenarios.AsNoTracking() on t.ScenarioId equals s.Id
            where t.Slug == slug && v.State == TaskState.Published
            select new { t.Id, t.Slug, ScenarioSlug = s.Slug, ScenarioName = s.Name, Version = v }
        ).FirstOrDefaultAsync();

        if (row is null)
        {
            return ApiResults.NotFound("task_not_found", "实验不存在或尚未发布");
        }

        var (checkpoints, stages) = ManifestProjector.Project(row.Version.Manifest.RootElement);
        var guide = ManifestProjector.ProjectGuide(row.Version.Manifest.RootElement);

        var attempts = await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == me.Id && !a.IsTrialRun)
            .Join(db.TaskVersions, a => a.TaskVersionId, v => v.Id, (a, v) => new { v.TaskId, a.Id, a.Status, a.Completion })
            .Where(x => x.TaskId == row.Id)
            .Select(x => new MyAttempt(x.Id, x.Status == AttemptStatus.Completed, ActiveStatuses.Contains(x.Status), x.Completion))
            .ToListAsync();
        var (state, completion) = CatalogRules.MyStatus(attempts);

        return Results.Json(new
        {
            slug = row.Slug,
            title = row.Version.Title,
            summary = row.Version.Summary,
            difficulty = row.Version.Difficulty,
            estimatedMinutes = row.Version.EstimatedMinutes,
            dbEngine = row.Version.DbEngine,
            topology = row.Version.Topology,
            tags = row.Version.Tags,
            knowledgePoints = row.Version.KnowledgePoints,
            scenario = new ScenarioRef(row.ScenarioSlug, row.ScenarioName),
            guide = new
            {
                enabled = guide.Enabled,
                background = guide.Background,
                prerequisites = guide.Prerequisites,
                goals = guide.Goals,
            },
            checkpoints = checkpoints.Select(c => new
            {
                id = c.Id,
                title = c.Title,
                weight = c.Weight,
                stage = c.Stage,
                hasHint = c.HasHint,
                guide = c.Guide is null
                    ? null
                    : new { goal = c.Guide.Goal, how = c.Guide.How, points = c.Guide.Points },
                hintLevels = new
                {
                    direction = c.HasDirectionHint,
                    method = c.HasMethodHint,
                    answer = c.HasAnswerHint,
                },
            }),
            stages = stages.Select(s => new { id = s.Id, title = s.Title }),
            my = new MyStatusDto(state, completion),
        });
    }

    /// <summary>F-02-02：故障案例入口；仅返回已发布且关联到已发布实验的案例。</summary>
    private static async Task<IResult> GetCases(HttpContext ctx, DtpDbContext db)
    {
        _ = CurrentUser.Require(ctx);

        var rows = await (
            from c in db.Cases.AsNoTracking()
            join t in db.Tasks.AsNoTracking() on c.TaskId equals t.Id
            join v in db.TaskVersions.AsNoTracking() on t.ActiveVersionId equals v.Id
            join s in db.Scenarios.AsNoTracking() on t.ScenarioId equals s.Id
            where c.Published && c.TaskId != null && v.State == TaskState.Published
            orderby c.Seq, c.Id
            select new
            {
                c.Slug,
                c.Title,
                c.Symptom,
                c.FaultId,
                TaskSlug = t.Slug,
                ScenarioSlug = s.Slug,
                ScenarioName = s.Name,
                Difficulty = v.Difficulty,
            }
        ).ToListAsync();

        return Results.Json(rows.Select(r => new
        {
            slug = r.Slug,
            title = r.Title,
            symptom = r.Symptom,
            faultId = r.FaultId,
            taskSlug = r.TaskSlug,
            scenario = new ScenarioRef(r.ScenarioSlug, r.ScenarioName),
            difficulty = r.Difficulty,
        }));
    }

    private static string EscapeLike(string input) =>
        input.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
