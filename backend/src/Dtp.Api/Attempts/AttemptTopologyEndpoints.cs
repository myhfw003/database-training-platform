using System.Text.Json;
using Dtp.Api.Auth;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Attempts;

/// <summary>
/// 拓扑视图（F-03-11 / F-11-02）：返回角色节点、容器状态与复制线程状态。
/// MySQL 复制查从库 SHOW REPLICA STATUS；PostgreSQL 复制查主库 pg_stat_replication。
/// </summary>
public static class AttemptTopologyEndpoints
{
    public static void MapAttemptTopologyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/v1/attempts").MapGet("/{id:long}/topology", GetTopology);
    }

    private static async Task<IResult> GetTopology(
        long id, HttpContext ctx, DtpDbContext db, WorkerSqlClient worker, ILogger<Program> logger)
    {
        var me = CurrentUser.Require(ctx);
        var attempt = await db.Attempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (attempt is null || (attempt.UserId != me.Id && !me.IsAdmin))
        {
            return ApiResults.NotFound("attempt_not_found", "实验尝试不存在");
        }
        var version = await db.TaskVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == attempt.TaskVersionId);
        var topology = version?.Topology ?? "single";
        var containerStates = await db.AttemptContainers.AsNoTracking()
            .Where(c => c.AttemptId == id && c.RemovedAt == null)
            .Select(c => new { role = c.Role.ToString(), state = c.State })
            .ToListAsync();
        var stateByRole = containerStates.ToDictionary(c => c.role, c => c.state, StringComparer.OrdinalIgnoreCase);

        (string Role, string Engine, string Image)[] specs = [];
        if (version is not null)
        {
            try
            {
                specs = ManifestSettings.RoleSpecs(version.Manifest.RootElement, topology);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "resolve role specs failed for attempt {AttemptId}", id);
            }
        }
        var engineByRole = specs.ToDictionary(s => s.Role, s => s.Engine, StringComparer.OrdinalIgnoreCase);
        var orderedRoles = ManifestSettings.RolesFor(topology).ToList();
        foreach (var role in stateByRole.Keys)
        {
            if (!orderedRoles.Contains(role, StringComparer.OrdinalIgnoreCase)) orderedRoles.Add(role);
        }
        if (orderedRoles.Count == 0) orderedRoles.Add("primary");

        object? replication = null;
        if (topology == "mysql-replication")
        {
            replication = await QueryMySqlReplicationAsync(id, me.Id, worker, ct: ctx.RequestAborted);
        }
        else if (topology == "pg-replication")
        {
            replication = await QueryPgReplicationAsync(id, me.Id, worker, ctx.RequestAborted);
        }

        var roles = orderedRoles.Select(role => new
        {
            role,
            engine = engineByRole.TryGetValue(role, out var engine) ? engine : (version?.DbEngine ?? ""),
            state = stateByRole.TryGetValue(role, out var st) ? st : "created",
            replication = string.Equals(role, ReplicationRole(topology), StringComparison.OrdinalIgnoreCase) ? replication : null,
        }).ToList();

        return Results.Json(new
        {
            attemptId = id,
            topology,
            dbEngine = version?.DbEngine,
            status = attempt.Status.ToString().ToLowerInvariant(),
            roles,
            refreshedAt = DateTimeOffset.UtcNow,
        });
    }

    private static string? ReplicationRole(string topology) => topology switch
    {
        "mysql-replication" => "replica",
        "pg-replication" => "primary",
        _ => null,
    };

    private static async Task<object> QueryMySqlReplicationAsync(long attemptId, long userId, WorkerSqlClient worker, CancellationToken ct)
    {
        var (status, body) = await worker.PostSqlExecAsync(attemptId, "replica", "SHOW REPLICA STATUS", userId, ct);
        if (status != 200) return Unavailable("从库不可连接或复制状态不可读（容器可能已停止）");
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
        {
            return Unavailable(ErrorOf(root) ?? "从库复制状态查询失败");
        }
        var rows = root.TryGetProperty("rows", out var rowsEl) && rowsEl.ValueKind == JsonValueKind.Array ? rowsEl : default;
        var columns = ColumnNames(root);
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0)
        {
            return new { status = "error", summary = "从库没有复制配置或复制未启动", details = new { } };
        }
        var row = rows[0];
        var io = Cell(row, columns, "Replica_IO_Running", "Slave_IO_Running");
        var sql = Cell(row, columns, "Replica_SQL_Running", "Slave_SQL_Running");
        var lag = Cell(row, columns, "Seconds_Behind_Source", "Seconds_Behind_Master");
        var healthy = string.Equals(io, "Yes", StringComparison.OrdinalIgnoreCase)
            && string.Equals(sql, "Yes", StringComparison.OrdinalIgnoreCase);
        var summary = healthy
            ? $"复制正常（IO=Yes，SQL=Yes，延迟 {lag ?? "0"} 秒）"
            : $"复制异常（IO={io ?? "?"}，SQL={sql ?? "?"}，延迟 {lag ?? "?"} 秒）";
        return new
        {
            status = healthy ? "ok" : "error",
            summary,
            details = new
            {
                ioRunning = io,
                sqlRunning = sql,
                lagSeconds = TryInt(lag),
            },
        };
    }

    private static async Task<object> QueryPgReplicationAsync(long attemptId, long userId, WorkerSqlClient worker, CancellationToken ct)
    {
        const string sql =
            "SELECT application_name, state, sync_state, COALESCE(EXTRACT(EPOCH FROM replay_lag), 0)::int AS replay_lag_seconds FROM pg_stat_replication";
        var (status, body) = await worker.PostSqlExecAsync(attemptId, "primary", sql, userId, ct);
        if (status != 200) return Unavailable("主库不可连接或复制状态不可读（容器可能已停止）");
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
        {
            return Unavailable(ErrorOf(root) ?? "主库复制状态查询失败");
        }
        var columns = ColumnNames(root);
        if (!root.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0)
        {
            return new { status = "error", summary = "从库未连接主库（pg_stat_replication 无记录）", details = new { } };
        }
        var row = rows[0];
        var state = Cell(row, columns, "state");
        var sync = Cell(row, columns, "sync_state");
        var lag = Cell(row, columns, "replay_lag_seconds");
        var healthy = string.Equals(state, "streaming", StringComparison.OrdinalIgnoreCase);
        var summary = healthy
            ? $"复制正常（state={state}，sync={sync ?? "?"}，延迟 {lag ?? "0"} 秒）"
            : $"复制异常（state={state ?? "?"}，sync={sync ?? "?"}）";
        return new
        {
            status = healthy ? "ok" : "error",
            summary,
            details = new { state, syncState = sync, lagSeconds = TryInt(lag) },
        };
    }

    private static object Unavailable(string summary) => new { status = "unavailable", summary, details = new { } };

    private static string? ErrorOf(JsonElement root)
    {
        if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object
            && err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
        {
            return msg.GetString();
        }
        return null;
    }

    private static List<string> ColumnNames(JsonElement root)
    {
        var names = new List<string>();
        if (root.TryGetProperty("columns", out var cols) && cols.ValueKind == JsonValueKind.Array)
        {
            foreach (var col in cols.EnumerateArray())
            {
                names.Add(col.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "");
            }
        }
        return names;
    }

    private static string? Cell(JsonElement row, List<string> columns, params string[] names)
    {
        foreach (var name in names)
        {
            var idx = columns.FindIndex(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            if (idx < 0 || row.ValueKind != JsonValueKind.Array || idx >= row.GetArrayLength()) continue;
            var value = row[idx];
            return value.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.True => "True",
                JsonValueKind.False => "False",
                _ => value.ToString(),
            };
        }
        return null;
    }

    private static int? TryInt(string? value) => int.TryParse(value, out var n) ? n : null;
}
