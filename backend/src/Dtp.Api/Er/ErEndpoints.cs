using System.Text.Json;
using Dtp.Api.Attempts;
using Dtp.Api.Auth;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Shared.Er;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Er;

/// <summary>ER 建模：模型版本持久化（乐观锁、最近 20 版 + 冻结版）、正向 DDL、反向导入（F-05、M6）。</summary>
public static class ErEndpoints
{
    private const int MaxModelBytes = 1024 * 1024;
    private const int KeepNonFrozenVersions = 20;

    public sealed record SaveModelRequest(JsonElement? Model, int? BaseVersion);
    public sealed record DdlRequest(string? Engine);
    public sealed record ImportRequest(string? Role);

    public static void MapErEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/attempts/{id:long}/er-model");
        group.MapGet("", GetModel);
        group.MapPut("", SaveModel);
        group.MapPost("/ddl", GenerateDdl);
        group.MapPost("/import", ImportFromSandbox);
    }

    private static async Task<IResult> GetModel(long id, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        var latest = await db.ErModels.AsNoTracking()
            .Where(m => m.AttemptId == id)
            .OrderByDescending(m => m.Version)
            .FirstOrDefaultAsync();
        var terminal = AttemptStateMachine.IsTerminal(attempt.Status);
        if (latest is null)
        {
            return Results.Json(new { version = 0, model = (object?)null, locked = terminal });
        }
        return Results.Json(new
        {
            version = latest.Version,
            model = latest.Model.RootElement,
            updatedAt = latest.CreatedAt,
            locked = terminal || latest.IsFrozen,
        });
    }

    private static async Task<IResult> SaveModel(long id, SaveModelRequest req, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        if (AttemptStateMachine.IsTerminal(attempt.Status))
        {
            return ApiResults.Conflict("er_model_locked", "实验已结束，ER 模型不再接受修改");
        }
        if (req.Model is not { ValueKind: JsonValueKind.Object } model)
        {
            return ApiResults.BadRequest("invalid_model", "缺少 model 对象");
        }
        var raw = model.GetRawText();
        if (System.Text.Encoding.UTF8.GetByteCount(raw) > MaxModelBytes)
        {
            return ApiResults.BadRequest("model_too_large", "ER 模型超过 1 MB 上限");
        }
        var validationError = ValidateModel(model);
        if (validationError is not null)
        {
            return ApiResults.BadRequest("invalid_model", validationError);
        }

        var now = DateTimeOffset.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync();
        var latestVersion = await db.ErModels
            .Where(m => m.AttemptId == id)
            .MaxAsync(m => (int?)m.Version) ?? 0;
        // 乐观锁：已有版本时必须携带最新 baseVersion（06 §3.4）
        var clientBase = req.BaseVersion ?? 0;
        if (latestVersion != clientBase)
        {
            return ApiResults.Conflict("er_model_conflict",
                $"ER 模型已被更新（当前版本 {latestVersion}，提交基于 {clientBase}），请刷新后重试");
        }
        var frozen = await db.ErModels.AnyAsync(m => m.AttemptId == id && m.IsFrozen);
        if (frozen)
        {
            return ApiResults.Conflict("er_model_locked", "ER 模型已冻结");
        }

        var entity = new ErModel
        {
            AttemptId = id,
            Version = latestVersion + 1,
            Model = JsonDocument.Parse(raw),
            IsFrozen = false,
            CreatedAt = now,
        };
        db.ErModels.Add(entity);
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        // 最近 20 个非冻结版本（03 §6）
        var stale = await db.ErModels
            .Where(m => m.AttemptId == id && !m.IsFrozen)
            .OrderByDescending(m => m.Version)
            .Skip(KeepNonFrozenVersions)
            .ToListAsync();
        if (stale.Count > 0)
        {
            db.ErModels.RemoveRange(stale);
            await db.SaveChangesAsync();
        }

        return Results.Json(new { version = entity.Version, updatedAt = entity.CreatedAt });
    }

    private static async Task<IResult> GenerateDdl(long id, DdlRequest req, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        var latest = await db.ErModels.AsNoTracking()
            .Where(m => m.AttemptId == id)
            .OrderByDescending(m => m.Version)
            .FirstOrDefaultAsync();
        if (latest is null)
        {
            return ApiResults.BadRequest("er_model_missing", "尚未保存 ER 模型");
        }

        var engine = NormalizeEngine(req.Engine);
        if (engine is null)
        {
            var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
            engine = NormalizeEngine(version?.DbEngine);
        }
        if (engine is null)
        {
            return ApiResults.BadRequest("engine_required", "请指定目标方言：mysql 或 postgresql");
        }

        try
        {
            var ddl = DdlGenerator.Generate(latest.Model.RootElement, engine);
            return Results.Json(new { engine, ddl, version = latest.Version });
        }
        catch (ArgumentException ex)
        {
            return ApiResults.BadRequest("invalid_model", ex.Message);
        }
    }

    private static async Task<IResult> ImportFromSandbox(
        long id, ImportRequest? req, HttpContext ctx, DtpDbContext db, WorkerSqlClient worker, ILogger<Program> logger)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        if (AttemptStateMachine.IsTerminal(attempt.Status))
        {
            return ApiResults.Conflict("er_model_locked", "实验已结束，不能再反向导入");
        }
        if (!AttemptStateMachine.CanOperate(attempt.Status))
        {
            return ApiResults.Conflict("attempt_not_ready", "实验尚未就绪");
        }
        var role = string.IsNullOrWhiteSpace(req?.Role) ? "primary" : req!.Role!.Trim();

        int statusCode;
        string body;
        try
        {
            (statusCode, body) = await worker.PostIntrospectAsync(id, role, ctx.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "worker introspect unavailable for attempt {AttemptId}", id);
            return ApiResults.Error(StatusCodes.Status502BadGateway, "worker_unavailable", "反向导入服务暂不可用");
        }
        if (statusCode != StatusCodes.Status200OK)
        {
            return ApiResults.Error(statusCode, "introspect_failed", "反向导入失败");
        }

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
        {
            var message = doc.RootElement.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var m)
                ? m.GetString() ?? "反向导入失败"
                : "反向导入失败";
            return ApiResults.BadRequest("introspect_failed", message);
        }
        var modelEl = doc.RootElement.GetProperty("model");
        // using 会在返回前释放 doc；返回对象里的 JsonElement 必须独立克隆，否则响应序列化时报 ObjectDisposedException
        var modelCopy = modelEl.Clone();

        var latestVersion = await db.ErModels.Where(m => m.AttemptId == id).MaxAsync(m => (int?)m.Version) ?? 0;
        var entity = new ErModel
        {
            AttemptId = id,
            Version = latestVersion + 1,
            Model = JsonDocument.Parse(modelEl.GetRawText()),
            IsFrozen = false,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.ErModels.Add(entity);
        await db.SaveChangesAsync();
        return Results.Json(new { version = entity.Version, model = modelCopy });
    }

    private static string? NormalizeEngine(string? engine)
    {
        var e = engine?.Trim().ToLowerInvariant();
        return e switch
        {
            "mysql" => "mysql",
            "postgresql" or "postgres" or "pg" => "postgresql",
            _ => null,
        };
    }

    public static string? ValidateModel(JsonElement model)
    {
        if (!model.TryGetProperty("tables", out var tables) || tables.ValueKind != JsonValueKind.Array)
        {
            return "模型缺少 tables 数组";
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tables.EnumerateArray())
        {
            if (table.ValueKind != JsonValueKind.Object
                || !table.TryGetProperty("name", out var tn) || tn.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(tn.GetString()))
            {
                return "每个表需要非空 name";
            }
            if (!names.Add(tn.GetString()!)) return $"表名重复：{tn.GetString()}";
            if (!table.TryGetProperty("columns", out var cols) || cols.ValueKind != JsonValueKind.Array || cols.GetArrayLength() == 0)
            {
                return $"表 {tn.GetString()} 至少需要一列";
            }
            var colNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var col in cols.EnumerateArray())
            {
                if (col.ValueKind != JsonValueKind.Object
                    || !col.TryGetProperty("name", out var cn) || cn.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(cn.GetString())
                    || !col.TryGetProperty("type", out var ct) || ct.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(ct.GetString()))
                {
                    return $"表 {tn.GetString()} 的列需要 name 与 type";
                }
                if (!colNames.Add(cn.GetString()!)) return $"表 {tn.GetString()} 列名重复：{cn.GetString()}";
            }
        }
        return null;
    }
}
