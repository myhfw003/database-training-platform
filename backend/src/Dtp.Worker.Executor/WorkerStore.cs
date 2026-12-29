using System.Text;
using Npgsql;

namespace Dtp.Worker.Executor;

public sealed record AttemptProvisionInfo(
    long AttemptId, long UserId, long TaskId, long TaskVersionId, string Status, string ManifestJson, string Topology, bool IsTrialRun);

public sealed record AttemptStatusRow(
    long Id, long UserId, string Status, DateTimeOffset DeadlineAt, DateTimeOffset? ProvisionedAt, DateTimeOffset? FinishedAt);

/// <summary>
/// Worker 直接访问元数据库的窄接口（Dapper 风格原生 SQL；只操作编排/网关需要的表，避免复制 API 的 EF 模型）。
/// </summary>
public sealed class WorkerStore
{
    public WorkerStore(string connectionString)
    {
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }
    public const int AuditCapPerAttempt = 5000;
    public const int AuditMaxBytes = 8 * 1024;

    private NpgsqlConnection Open() => new(ConnectionString);

    public async Task<AttemptProvisionInfo?> GetProvisionInfoAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT a.id, a.user_id, tv.task_id, a.task_version_id, a.status::text, tv.manifest::text, tv.topology, a.is_trial_run
            FROM attempts a JOIN task_versions tv ON tv.id = a.task_version_id
            WHERE a.id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new AttemptProvisionInfo(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetBoolean(7));
    }

    public async Task<string?> GetAttemptStatusAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT status::text FROM attempts WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        return (string?)await cmd.ExecuteScalarAsync(ct);
    }

    public async Task<bool> IsOperationalAsync(long attemptId, CancellationToken ct)
    {
        var status = await GetAttemptStatusAsync(attemptId, ct);
        return status is "ready" or "active";
    }

    /// <summary>Queued → Provisioning（幂等：已在 Provisioning 时返回 true 供重试继续）。</summary>
    public async Task<bool> TryMarkProvisioningAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        string? status;
        await using (var select = new NpgsqlCommand("SELECT status::text FROM attempts WHERE id = @id FOR UPDATE", conn, tx))
        {
            select.Parameters.AddWithValue("id", attemptId);
            status = (string?)await select.ExecuteScalarAsync(ct);
        }
        if (status is not ("queued" or "provisioning"))
        {
            await tx.RollbackAsync(ct);
            return false;
        }
        if (status == "queued")
        {
            await using var update = new NpgsqlCommand("""
                UPDATE attempts SET status = 'provisioning'::attempt_status, updated_at = now() WHERE id = @id;
                INSERT INTO attempt_events (attempt_id, occurred_at, from_status, to_status, actor, reason)
                VALUES (@id, now(), 'queued'::attempt_status, 'provisioning'::attempt_status, 'worker', 'provision_started');
                """, conn, tx);
            update.Parameters.AddWithValue("id", attemptId);
            await update.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>Ready → Active（首次操作/终端连接）。返回是否发生了迁移。</summary>
    public async Task<bool> ActivateIfReadyAsync(long attemptId, long? userId, string reason, int idleTimeoutSeconds, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        string? status;
        await using (var select = new NpgsqlCommand("SELECT status::text FROM attempts WHERE id = @id FOR UPDATE", conn, tx))
        {
            select.Parameters.AddWithValue("id", attemptId);
            status = (string?)await select.ExecuteScalarAsync(ct);
        }
        if (status != "ready")
        {
            await tx.RollbackAsync(ct);
            return false;
        }
        await using (var update = new NpgsqlCommand("""
            UPDATE attempts
            SET status = 'active'::attempt_status,
                started_at = COALESCE(started_at, now()),
                deadline_at = now() + (@timeout * interval '1 second'),
                last_activity_at = now(),
                updated_at = now()
            WHERE id = @id
            """, conn, tx))
        {
            update.Parameters.AddWithValue("id", attemptId);
            update.Parameters.AddWithValue("timeout", idleTimeoutSeconds);
            await update.ExecuteNonQueryAsync(ct);
        }
        await using (var ev = new NpgsqlCommand("""
            INSERT INTO attempt_events (attempt_id, occurred_at, from_status, to_status, actor, actor_user_id, reason)
            VALUES (@id, now(), 'ready'::attempt_status, 'active'::attempt_status, 'user', @userId, @reason)
            """, conn, tx))
        {
            ev.Parameters.AddWithValue("id", attemptId);
            ev.Parameters.AddWithValue("userId", (object?)userId ?? DBNull.Value);
            ev.Parameters.AddWithValue("reason", reason);
            await ev.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<int> GetIdleTimeoutSecondsAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT COALESCE((tv.manifest->'limits'->>'timeoutSeconds')::int, tv.estimated_minutes * 60)
            FROM attempts a JOIN task_versions tv ON tv.id = a.task_version_id
            WHERE a.id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is int i ? i : 120 * 60;
    }

    public async Task TouchActivityAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("UPDATE attempts SET last_activity_at = now() WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpsertContainerAsync(long attemptId, string role, string containerName, string containerId, string networkName, string state, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO attempt_containers (attempt_id, role, container_name, container_id, network_name, state, created_at)
            VALUES (@attemptId, @role::container_role, @name, @cid, @network, @state, now())
            ON CONFLICT (attempt_id, role) DO UPDATE
            SET container_name = EXCLUDED.container_name, container_id = EXCLUDED.container_id,
                network_name = EXCLUDED.network_name, state = EXCLUDED.state, removed_at = NULL
            """, conn);
        cmd.Parameters.AddWithValue("attemptId", attemptId);
        cmd.Parameters.AddWithValue("role", role);
        cmd.Parameters.AddWithValue("name", containerName);
        cmd.Parameters.AddWithValue("cid", containerId);
        cmd.Parameters.AddWithValue("network", networkName);
        cmd.Parameters.AddWithValue("state", state);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetContainerStateAsync(long attemptId, string role, string state, bool removed, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE attempt_containers
            SET state = @state, removed_at = CASE WHEN @removed THEN now() ELSE removed_at END
            WHERE attempt_id = @attemptId AND role = @role::container_role
            """, conn);
        cmd.Parameters.AddWithValue("attemptId", attemptId);
        cmd.Parameters.AddWithValue("role", role);
        cmd.Parameters.AddWithValue("state", state);
        cmd.Parameters.AddWithValue("removed", removed);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task AppendEventAsync(long attemptId, string? fromStatus, string toStatus, string actor, long? actorUserId, string reason, string? detailJson, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO attempt_events (attempt_id, occurred_at, from_status, to_status, actor, actor_user_id, reason, detail)
            VALUES (@attemptId, now(),
                    CASE WHEN @from IS NULL THEN NULL ELSE @from::attempt_status END,
                    @to::attempt_status, @actor, @actorUserId, @reason,
                    CASE WHEN @detail IS NULL THEN NULL ELSE @detail::jsonb END)
            """, conn);
        cmd.Parameters.AddWithValue("attemptId", attemptId);
        cmd.Parameters.AddWithValue("from", (object?)fromStatus ?? DBNull.Value);
        cmd.Parameters.AddWithValue("to", toStatus);
        cmd.Parameters.AddWithValue("actor", actor);
        cmd.Parameters.AddWithValue("actorUserId", (object?)actorUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("reason", reason);
        cmd.Parameters.AddWithValue("detail", (object?)detailJson ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task InsertAuditAsync(
        long attemptId, string source, string? role, string text, int? exitCode, int durationMs,
        int? rowsAffected, bool truncated, string? error, CancellationToken ct)
    {
        var (stored, wasTruncated) = TruncateAuditText(text);
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO operation_audit (attempt_id, seq, occurred_at, source, role, text, exit_code, duration_ms, rows_affected, truncated, error)
            SELECT @attemptId,
                   COALESCE((SELECT MAX(seq) FROM operation_audit WHERE attempt_id = @attemptId), 0) + 1,
                   now(), @source::audit_source,
                   CASE WHEN @role IS NULL THEN NULL ELSE @role::container_role END,
                   @text, @exitCode, @durationMs, @rowsAffected, @truncated, @error
            WHERE (SELECT COUNT(*) FROM operation_audit WHERE attempt_id = @attemptId) < @cap
            """, conn);
        cmd.Parameters.AddWithValue("attemptId", attemptId);
        cmd.Parameters.AddWithValue("source", source);
        cmd.Parameters.AddWithValue("role", (object?)role ?? DBNull.Value);
        cmd.Parameters.AddWithValue("text", stored);
        cmd.Parameters.AddWithValue("exitCode", (object?)exitCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("durationMs", durationMs);
        cmd.Parameters.AddWithValue("rowsAffected", (object?)rowsAffected ?? DBNull.Value);
        cmd.Parameters.AddWithValue("truncated", truncated || wasTruncated);
        cmd.Parameters.AddWithValue("error", (object?)error ?? DBNull.Value);
        cmd.Parameters.AddWithValue("cap", AuditCapPerAttempt);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>03 §4.4：>8 KB 截头 2 KB + 留尾 2 KB（按字符近似，避免切坏多字节计数；实际字节数 ≤ 约 8 KB）。</summary>
    public static (string Text, bool Truncated) TruncateAuditText(string text)
    {
        if (text is null) return ("", false);
        if (Encoding.UTF8.GetByteCount(text) <= AuditMaxBytes) return (text, false);
        const int headChars = 1024;
        const int tailChars = 1024;
        if (text.Length <= headChars + tailChars) return (text[..Math.Min(text.Length, headChars)], true);
        return (text[..headChars] + "\n…[截断]…\n" + text[^tailChars..], true);
    }

    // ---- Reaper 辅助 ----

    public async Task<IReadOnlyList<AttemptStatusRow>> GetAttemptsByStatusAsync(string[] statuses, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT id, user_id, status::text, deadline_at, provisioned_at, finished_at
            FROM attempts
            WHERE status::text = ANY(@statuses)
            """, conn);
        cmd.Parameters.AddWithValue("statuses", statuses);
        var list = new List<AttemptStatusRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new AttemptStatusRow(
                r.GetInt64(0), r.GetInt64(1), r.GetString(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5)));
        }
        return list;
    }

    public async Task<IReadOnlyList<(long Id, long UserId, string Status, DateTimeOffset? FinishedAt)>> GetAttemptStatesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var arr = ids.Distinct().ToArray();
        var result = new List<(long, long, string, DateTimeOffset?)>();
        if (arr.Length == 0) return result;
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT id, user_id, status::text, finished_at FROM attempts WHERE id = ANY(@ids)", conn);
        cmd.Parameters.AddWithValue("ids", arr);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            result.Add((r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3)));
        }
        return result;
    }

    public async Task MarkContainersRemovedAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE attempt_containers SET state = 'removed', removed_at = now()
            WHERE attempt_id = @id AND removed_at IS NULL
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>把租约过期的作业重新排队；超过重试上限的标记失败并返回这些作业供 Reaper 处理 attempt。</summary>
    public async Task<IReadOnlyList<(long JobId, long AttemptId, string JobType, string? LastError)>> RequeueExpiredLeasesAsync(CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        var expired = new List<(long Id, long AttemptId, string Type, int Count, int Max)>();
        await using (var tx = await conn.BeginTransactionAsync(ct))
        {
            await using (var select = new NpgsqlCommand("""
                SELECT id, attempt_id, job_type::text, attempt_count, max_attempts
                FROM attempt_jobs
                WHERE status = 'leased' AND lease_expires_at < now()
                FOR UPDATE SKIP LOCKED
                """, conn, tx))
            await using (var r = await select.ExecuteReaderAsync(ct))
            {
                while (await r.ReadAsync(ct))
                {
                    expired.Add((r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4)));
                }
            }

            foreach (var job in expired)
            {
                if (job.Count < job.Max)
                {
                    await using var upd = new NpgsqlCommand("""
                        UPDATE attempt_jobs SET status = 'pending', leased_by = NULL, lease_expires_at = NULL,
                               available_at = now(), last_error = 'lease_expired'
                        WHERE id = @id
                        """, conn, tx);
                    upd.Parameters.AddWithValue("id", job.Id);
                    await upd.ExecuteNonQueryAsync(ct);
                }
            }
            await tx.CommitAsync(ct);
        }

        return expired
            .Where(j => j.Count >= j.Max)
            .Select(j => (j.Id, j.AttemptId, j.Type, (string?)"租约过期且超过重试上限"))
            .ToList();
    }

    public async Task FailJobAsync(long jobId, string error, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("UPDATE attempt_jobs SET status = 'failed', finished_at = now(), last_error = @err, leased_by = NULL, lease_expires_at = NULL WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", jobId);
        cmd.Parameters.AddWithValue("err", error);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SaveContainerHealthAsync(long attemptId, CancellationToken ct) { /* placeholder for 07 §6 disk checks in later milestones */ }
}
