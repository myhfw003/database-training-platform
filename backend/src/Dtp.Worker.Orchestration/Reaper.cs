using System.Text.Json;
using Dtp.Shared.Internal;
using Dtp.Worker.Executor;
using Docker.DotNet.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dtp.Worker.Orchestration;

/// <summary>
/// 清理与超时扫描（02 §6.3、§11.5）：租约过期重排、Ready 租约/Active 空闲超时、孤儿容器与网络、过期工作区目录。
/// </summary>
public sealed class Reaper(
    WorkerStore store,
    DockerSandboxClient docker,
    InternalEventClient events,
    IOptions<SandboxOptions> sandboxOptions,
    IOptions<OrchestrationOptions> options,
    ILogger<Reaper> logger) : BackgroundService
{
    private readonly SandboxOptions _sandbox = sandboxOptions.Value;
    private readonly OrchestrationOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("reaper started (interval 30s)");
        // Worker 重启后内存中的沙箱凭据与会话已丢失：启动时先清理遗留容器并把对应尝试标记为失败，避免用户卡在 Ready/Active
        try
        {
            await RecoverLostSandboxesAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "recover lost sandboxes failed; will retry via orphans cleanup");
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "reaper cycle failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常关闭
        }
    }

    private async Task RecoverLostSandboxesAsync(CancellationToken ct)
    {
        var lost = await store.GetLostSandboxAttemptsAsync(ct);
        foreach (var attempt in lost)
        {
            logger.LogWarning("attempt {AttemptId} lost its sandbox session after worker restart (status={Status}); cleaning up",
                attempt.Id, attempt.Status);
            try
            {
                await docker.RemoveAttemptObjectsAsync(attempt.Id, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "remove containers of lost attempt {AttemptId} failed", attempt.Id);
            }
            await store.FailLostSandboxAttemptAsync(attempt.Id, "worker_restarted", ct);
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        await RequeueExpiredLeasesAsync(ct);
        await ExpireAttemptsAsync(ct);
        await CheckWorkspaceQuotaAsync(ct);
        await CleanOrphansAsync(ct);
        await CleanOldWorkspacesAsync(ct);
    }

    /// <summary>
    /// 公测 P0 兜底：/workspace 为宿主 bind mount 不受容器存储配额约束，周期扫描并终止超限尝试（容器可写层另由 --storage-opt size 硬限制）。
    /// </summary>
    private async Task CheckWorkspaceQuotaAsync(CancellationToken ct)
    {
        if (_sandbox.DiskLimitMiB <= 0) return;
        var limitBytes = _sandbox.DiskLimitMiB * 1024L * 1024L;
        var active = await store.GetAttemptsByStatusAsync(["ready", "active"], ct);
        foreach (var attempt in active)
        {
            var workspace = SandboxPaths.WorkspaceDir(_sandbox.DataDir, attempt.Id);
            if (!Directory.Exists(workspace)) continue;
            long total = 0;
            try
            {
                foreach (var file in Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories))
                {
                    total += new FileInfo(file).Length;
                    if (total > limitBytes) break;
                }
            }
            catch (IOException)
            {
                continue;
            }
            if (total <= limitBytes) continue;
            logger.LogWarning("attempt {AttemptId} workspace exceeds quota ({Bytes} > {Limit} bytes); terminating",
                attempt.Id, total, limitBytes);
            try
            {
                await docker.RemoveAttemptObjectsAsync(attempt.Id, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "remove containers of over-quota attempt {AttemptId} failed", attempt.Id);
            }
            await store.FailLostSandboxAttemptAsync(attempt.Id, "disk_quota_exceeded", ct);
        }
    }

    private async Task RequeueExpiredLeasesAsync(CancellationToken ct)
    {
        var exhausted = await store.RequeueExpiredLeasesAsync(ct);
        foreach (var job in exhausted)
        {
            await store.FailJobAsync(job.JobId, job.LastError ?? "lease_expired", ct);
            if (job.JobType == JobTypes.Provision)
            {
                try
                {
                    await events.SendAsync(job.AttemptId,
                        new AttemptEventRequest("failed", "reaper", "lease_expired"), ct);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "notify provision failure failed for attempt {AttemptId}", job.AttemptId);
                }
            }
            if (job.JobType == JobTypes.Destroy)
            {
                // 销毁失败超过上限：继续由孤儿扫描兜底清理
                logger.LogWarning("destroy job {JobId} exhausted retries for attempt {AttemptId}", job.JobId, job.AttemptId);
            }
        }
    }

    private async Task ExpireAttemptsAsync(CancellationToken ct)
    {
        var attempts = await store.GetAttemptsByStatusAsync(["ready", "active"], ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var a in attempts)
        {
            var readyLeaseExpired = a.Status == "ready"
                                    && a.ProvisionedAt is { } provisioned
                                    && provisioned.AddMinutes(_options.ReadyLeaseMinutes) <= now;
            var idleExpired = a.Status == "active" && a.DeadlineAt <= now;
            if (!readyLeaseExpired && !idleExpired) continue;

            var reason = a.Status == "ready" ? "ready_lease_expired" : "idle_timeout";
            try
            {
                var applied = await events.SendAsync(a.Id, new AttemptEventRequest("expired", "reaper", reason), ct);
                logger.LogInformation("expire attempt {AttemptId} ({Reason}) applied={Applied}", a.Id, reason, applied);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "failed to expire attempt {AttemptId}; retry next cycle", a.Id);
            }
        }
    }

    private async Task CleanOrphansAsync(CancellationToken ct)
    {
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-5);
        var containers = await docker.ListManagedContainersAsync(ct);
        var attemptIds = containers
            .Select(c => ParseAttemptId(c.Labels))
            .Where(id => id > 0)
            .Distinct()
            .ToList();
        var states = (await store.GetAttemptStatesAsync(attemptIds, ct))
            .ToDictionary(s => s.Id, s => s);

        foreach (var container in containers)
        {
            var attemptId = ParseAttemptId(container.Labels);
            var removable = attemptId <= 0
                            || !states.TryGetValue(attemptId, out var state)
                            || (IsTerminal(state.Status) && state.FinishedAt is { } finished && finished <= cutoff);
            if (!removable) continue;
            logger.LogInformation("removing orphan container {Name} (attempt {AttemptId})", container.Names?.FirstOrDefault(), attemptId);
            await docker.RemoveContainerAsync(container.ID, ct);
            if (attemptId > 0)
            {
                await store.MarkContainersRemovedAsync(attemptId, ct);
            }
        }

        var networks = await docker.Client.Networks.ListNetworksAsync(new NetworksListParameters
        {
            Filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["label"] = new Dictionary<string, bool> { ["dtp.managed=true"] = true },
            },
        }, ct);
        foreach (var network in networks)
        {
            var attemptId = ParseAttemptId(network.Labels);
            var removable = attemptId <= 0
                            || !states.TryGetValue(attemptId, out var state)
                            || (IsTerminal(state.Status) && state.FinishedAt is { } finished && finished <= cutoff);
            if (!removable) continue;
            await docker.DisconnectSelfAsync(network.ID, ct);
            try
            {
                await docker.Client.Networks.DeleteNetworkAsync(network.ID, ct);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "network {NetworkId} still in use", network.ID);
            }
        }
    }

    private async Task CleanOldWorkspacesAsync(CancellationToken ct)
    {
        var attemptsRoot = Path.Combine(_sandbox.DataDir, "attempts");
        if (!Directory.Exists(attemptsRoot)) return;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-7);
        var dirs = Directory.GetDirectories(attemptsRoot);
        var ids = new List<long>();
        foreach (var dir in dirs)
        {
            if (long.TryParse(Path.GetFileName(dir), out var id)) ids.Add(id);
        }
        var states = (await store.GetAttemptStatesAsync(ids, ct)).ToDictionary(s => s.Id, s => s);
        foreach (var id in ids)
        {
            if (!states.TryGetValue(id, out var state)) continue;
            if (!IsTerminal(state.Status) || state.FinishedAt is not { } finished || finished > cutoff) continue;
            try
            {
                Directory.Delete(Path.Combine(attemptsRoot, id.ToString()), recursive: true);
                logger.LogInformation("removed expired workspace of attempt {AttemptId}", id);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "failed to remove workspace of attempt {AttemptId}", id);
            }
        }
    }

    private static bool IsTerminal(string status) =>
        status is "completed" or "failed" or "expired" or "cancelled";

    private static long ParseAttemptId(IDictionary<string, string>? labels)
    {
        if (labels is null) return 0;
        foreach (var kv in labels)
        {
            if (kv.Key == "dtp.attempt_id" && long.TryParse(kv.Value, out var id)) return id;
        }
        return 0;
    }
}
