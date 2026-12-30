using System.Globalization;
using System.Text;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Dtp.Shared;
using Dtp.Shared.Health;
using Dtp.Shared.Storage;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Admin;

/// <summary>
/// Prometheus 文本格式指标（07 §6 公测 P1）：仅 API 内网端口 8080 暴露，nginx 显式 404，不对外发布。
/// 指标由元数据库实时查询聚合，适合 15–60 秒抓取间隔。
/// </summary>
public static class MetricsEndpoints
{
    public static void MapMetricsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/metrics", GetMetrics).AllowAnonymous();
    }

    private static async Task<IResult> GetMetrics(DtpDbContext db, IConfiguration config, IHttpClientFactory httpFactory, ObjectStorageClient objectStore)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        sb.Append("# HELP dtp_build_info 平台版本信息\n# TYPE dtp_build_info gauge\n");
        sb.Append($"dtp_build_info{{version=\"{Escape(AppInfo.Version)}\"}} 1\n");

        var statusCounts = await db.Attempts.AsNoTracking()
            .GroupBy(a => a.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync();
        sb.Append("# HELP dtp_attempts_total 各状态实验尝试数\n# TYPE dtp_attempts_total gauge\n");
        foreach (var row in statusCounts)
        {
            sb.Append($"dtp_attempts_total{{status=\"{Escape(row.Key.ToString().ToLowerInvariant())}\"}} {row.Count.ToString(inv)}\n");
        }
        var active = statusCounts.Where(x => x.Key is AttemptStatus.Ready or AttemptStatus.Active).Sum(x => x.Count);
        sb.Append("# HELP dtp_active_attempts 处于 ready/active 的尝试数\n# TYPE dtp_active_attempts gauge\n");
        sb.Append($"dtp_active_attempts {active.ToString(inv)}\n");

        var queueLength = await db.AttemptJobs.AsNoTracking().CountAsync(j => j.Status == JobStatus.Pending);
        sb.Append("# HELP dtp_queue_length 待处理作业数\n# TYPE dtp_queue_length gauge\n");
        sb.Append($"dtp_queue_length {queueLength.ToString(inv)}\n");

        var activeContainers = await db.AttemptContainers.AsNoTracking()
            .CountAsync(c => c.RemovedAt == null && c.ContainerId != null);
        sb.Append("# HELP dtp_active_containers 未移除的沙箱容器记录数\n# TYPE dtp_active_containers gauge\n");
        sb.Append($"dtp_active_containers {activeContainers.ToString(inv)}\n");

        var usersTotal = await db.Users.AsNoTracking().CountAsync();
        var usersDisabled = await db.Users.AsNoTracking().CountAsync(u => u.DisabledAt != null);
        sb.Append("# HELP dtp_users_total 注册用户数（按禁用状态）\n# TYPE dtp_users_total gauge\n");
        sb.Append($"dtp_users_total{{state=\"active\"}} {(usersTotal - usersDisabled).ToString(inv)}\n");
        sb.Append($"dtp_users_total{{state=\"disabled\"}} {usersDisabled.ToString(inv)}\n");

        var published = await db.TaskVersions.AsNoTracking().CountAsync(v => v.State == TaskState.Published);
        var trial = await db.TaskVersions.AsNoTracking().CountAsync(v => v.State == TaskState.Trial);
        sb.Append("# HELP dtp_packages_total 实验包版本数（按状态）\n# TYPE dtp_packages_total gauge\n");
        sb.Append($"dtp_packages_total{{state=\"published\"}} {published.ToString(inv)}\n");
        sb.Append($"dtp_packages_total{{state=\"trial\"}} {trial.ToString(inv)}\n");

        // 组件连通性
        double pgUp = 0, swUp = 0, workerUp = 0;
        try { pgUp = await db.Database.CanConnectAsync() ? 1 : 0; } catch { pgUp = 0; }
        if (objectStore.Enabled)
        {
            try { swUp = await objectStore.HeadBucketAsync(CancellationToken.None) ? 1 : 0; }
            catch { swUp = 0; }
        }
        else
        {
            try
            {
                Directory.CreateDirectory(config["Storage:DataDir"] ?? "/data/dtp");
                swUp = 1;
            }
            catch { swUp = 0; }
        }
        try
        {
            var http = httpFactory.CreateClient("probe");
            var workerBase = config["Worker:InternalBaseUrl"] ?? "http://worker:5101";
            using var resp = await http.GetAsync(workerBase.TrimEnd('/') + "/healthz");
            workerUp = (int)resp.StatusCode < 500 ? 1 : 0;
        }
        catch { workerUp = 0; }
        sb.Append("# HELP dtp_up 依赖组件存活（1=正常，0=异常）\n# TYPE dtp_up gauge\n");
        sb.Append($"dtp_up{{component=\"postgres\"}} {pgUp.ToString(inv)}\n");
        sb.Append($"dtp_up{{component=\"{(objectStore.Enabled ? "minio" : "storage")}\"}} {swUp.ToString(inv)}\n");
        sb.Append($"dtp_up{{component=\"worker\"}} {workerUp.ToString(inv)}\n");

        // 数据目录磁盘
        try
        {
            var dataDir = config["Storage:DataDir"] ?? "/data/dtp";
            Directory.CreateDirectory(dataDir);
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dataDir))!);
            if (drive.TotalSize > 0)
            {
                var used = 100.0 * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize;
                sb.Append("# HELP dtp_disk_used_percent 数据目录所在分区使用率\n# TYPE dtp_disk_used_percent gauge\n");
                sb.Append($"dtp_disk_used_percent {used.ToString("F2", inv)}\n");
            }
        }
        catch
        {
            // 忽略磁盘指标失败
        }

        return Results.Text(sb.ToString(), "text/plain; version=0.0.4; charset=utf-8");
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ");
}
