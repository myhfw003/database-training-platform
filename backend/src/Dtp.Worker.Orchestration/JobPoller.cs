using System.Text.Json;
using Dtp.Shared.Internal;
using Dtp.Worker.Executor;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Dtp.Worker.Orchestration;

public sealed record JobLease(
    long JobId, long AttemptId, string JobType, JsonDocument Payload, int AttemptCount, int MaxAttempts);

/// <summary>
/// 作业轮询（02 §6.2、03 §4.3）：FOR UPDATE SKIP LOCKED 领取 → leased + 30 秒租约 →
/// 独立 PeriodicTimer 每 10 秒续租 → 完成/失败回写；Provisioning 并发受信号量限制（默认 5）。
/// </summary>
public sealed class JobPoller(
    WorkerStore store,
    AttemptOrchestrator orchestrator,
    InternalEventClient events,
    IOptions<OrchestrationOptions> options,
    IOptions<SandboxOptions> sandboxOptions,
    WorkerRuntimeSettings runtimeSettings,
    ILogger<JobPoller> logger) : BackgroundService
{
    private readonly OrchestrationOptions _options = options.Value;
    private readonly SandboxOptions _sandbox = sandboxOptions.Value;
    private int _provisionInFlight;
    private int _otherInFlight;
    private DateTimeOffset _lastCapWarnAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("job poller started ({WorkerId})", _options.WorkerId);
        var inflight = new List<Task>();
        while (!stoppingToken.IsCancellationRequested)
        {
            inflight.RemoveAll(t => t.IsCompleted);
            var started = false;

            if (Volatile.Read(ref _provisionInFlight) < runtimeSettings.ProvisionConcurrency)
            {
                var lease = await TryClaimAsync(provisionOnly: true, stoppingToken);
                if (lease is not null)
                {
                    Interlocked.Increment(ref _provisionInFlight);
                    inflight.Add(RunClaimedAsync(lease, isProvision: true, stoppingToken));
                    started = true;
                }
            }
            if (Volatile.Read(ref _otherInFlight) < _options.OtherConcurrency)
            {
                var lease = await TryClaimAsync(provisionOnly: false, stoppingToken);
                if (lease is not null)
                {
                    Interlocked.Increment(ref _otherInFlight);
                    inflight.Add(RunClaimedAsync(lease, isProvision: false, stoppingToken));
                    started = true;
                }
            }

            if (!started)
            {
                try
                {
                    await Task.Delay(_options.PollIntervalMs, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        try
        {
            await Task.WhenAll(inflight).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "in-flight jobs did not finish before shutdown");
        }
    }

    private async Task<JobLease?> TryClaimAsync(bool provisionOnly, CancellationToken ct)
    {
        try
        {
            await using var conn = new NpgsqlConnection(store.ConnectionString);
            await conn.OpenAsync(ct);
            if (provisionOnly)
            {
                // 方案 A：全局活跃沙箱上限（provisioning+ready+active，含已领取的 provision 作业）；超限时作业保持 pending，尝试保持 queued 排队
                var maxActive = runtimeSettings.MaxActiveAttempts;
                if (maxActive > 0)
                {
                    await using var countCmd = new NpgsqlCommand("""
                        SELECT COUNT(*) FROM attempts a
                        WHERE a.status IN ('provisioning'::attempt_status, 'ready'::attempt_status, 'active'::attempt_status)
                           OR EXISTS (
                               SELECT 1 FROM attempt_jobs j
                               WHERE j.attempt_id = a.id AND j.job_type = 'provision' AND j.status = 'leased'
                           )
                        """, conn);
                    var active = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct));
                    if (active >= maxActive)
                    {
                        if (DateTimeOffset.UtcNow - _lastCapWarnAt >= TimeSpan.FromSeconds(30))
                        {
                            _lastCapWarnAt = DateTimeOffset.UtcNow;
                            logger.LogInformation("active attempts at cap {Active}/{Max}, new provision jobs stay queued", active, maxActive);
                        }
                        return null;
                    }
                }
            }
            var filter = provisionOnly ? "j.job_type = 'provision'" : "j.job_type <> 'provision'";
            await using var cmd = new NpgsqlCommand($"""
                WITH candidate AS (
                    SELECT j.id
                    FROM attempt_jobs j
                    WHERE j.status = 'pending' AND j.available_at <= now() AND {filter}
                    ORDER BY j.priority, j.id
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                )
                UPDATE attempt_jobs j
                SET status = 'leased'::job_status,
                    leased_by = @worker,
                    lease_expires_at = now() + (@lease * interval '1 second'),
                    attempt_count = j.attempt_count + 1
                FROM candidate
                WHERE j.id = candidate.id
                RETURNING j.id, j.attempt_id, j.job_type::text, j.payload::text, j.attempt_count, j.max_attempts
                """, conn);
            cmd.Parameters.AddWithValue("worker", _options.WorkerId);
            cmd.Parameters.AddWithValue("lease", _options.LeaseSeconds);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            var payload = JsonDocument.Parse(r.GetString(3));
            return new JobLease(r.GetInt64(0), r.GetInt64(1), r.GetString(2), payload, r.GetInt32(4), r.GetInt32(5));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "claim job failed");
            return null;
        }
    }

    private async Task RunClaimedAsync(JobLease lease, bool isProvision, CancellationToken stoppingToken)
    {
        try
        {
            using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            jobCts.CancelAfter(TimeSpan.FromMinutes(5));
            var heartbeat = HeartbeatAsync(lease.JobId, jobCts.Token);
            try
            {
                await orchestrator.HandleAsync(lease, jobCts.Token);
                await CompleteJobAsync(lease.JobId, "done", null, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "job {JobId} ({JobType}) for attempt {AttemptId} failed", lease.JobId, lease.JobType, lease.AttemptId);
                await HandleJobFailureAsync(lease, ex.GetBaseException().Message, CancellationToken.None);
                if (isProvision && lease.JobType == JobTypes.Provision)
                {
                    // 失败事件由 orchestrator 上报；这里只记录作业状态
                }
            }
            finally
            {
                jobCts.Cancel();
                try
                {
                    await heartbeat;
                }
                catch
                {
                    // 心跳停止时的取消失败忽略
                }
            }
        }
        finally
        {
            if (isProvision) Interlocked.Decrement(ref _provisionInFlight);
            else Interlocked.Decrement(ref _otherInFlight);
        }
    }

    private async Task HeartbeatAsync(long jobId, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.HeartbeatSeconds));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                await using var conn = new NpgsqlConnection(store.ConnectionString);
                await conn.OpenAsync(ct);
                await using var cmd = new NpgsqlCommand("""
                    UPDATE attempt_jobs SET lease_expires_at = now() + (@lease * interval '1 second')
                    WHERE id = @id AND leased_by = @worker AND status = 'leased'::job_status
                    """, conn);
                cmd.Parameters.AddWithValue("id", jobId);
                cmd.Parameters.AddWithValue("worker", _options.WorkerId);
                cmd.Parameters.AddWithValue("lease", _options.LeaseSeconds);
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常结束
        }
    }

    private async Task CompleteJobAsync(long jobId, string status, string? error, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(store.ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE attempt_jobs
            SET status = @status::job_status, finished_at = now(), last_error = @error,
                leased_by = NULL, lease_expires_at = NULL
            WHERE id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", jobId);
        cmd.Parameters.AddWithValue("status", status);
        cmd.Parameters.AddWithValue("error", (object?)error ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task HandleJobFailureAsync(JobLease lease, string error, CancellationToken ct)
    {
        if (lease.AttemptCount >= lease.MaxAttempts)
        {
            await CompleteJobAsync(lease.JobId, "failed", Truncate(error), ct);
            if (lease.JobType == JobTypes.Provision)
            {
                try
                {
                    await events.SendAsync(lease.AttemptId, new AttemptEventRequest("failed", "worker", "provision_failed"), ct);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "failed to notify API about provision failure for attempt {AttemptId}", lease.AttemptId);
                }
            }
            return;
        }

        // 退避后重试（03 §4.3 attempt_count / max_attempts）
        await using var conn = new NpgsqlConnection(store.ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE attempt_jobs
            SET status = 'pending'::job_status, leased_by = NULL, lease_expires_at = NULL,
                available_at = now() + (@backoff * interval '1 second'), last_error = @error
            WHERE id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", lease.JobId);
        cmd.Parameters.AddWithValue("backoff", lease.AttemptCount * 5);
        cmd.Parameters.AddWithValue("error", Truncate(error));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static string Truncate(string text) => text.Length <= 2000 ? text : text[..2000];
}
