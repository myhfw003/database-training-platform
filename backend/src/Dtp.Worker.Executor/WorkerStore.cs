using System.Text;
using Npgsql;

namespace Dtp.Worker.Executor;

public sealed record AttemptProvisionInfo(
    long AttemptId, long UserId, long TaskId, long TaskVersionId, string Status, string ManifestJson, string Topology, bool IsTrialRun,
    long Seed, string DerivedParamsJson, string PackageObjectKey);

public sealed record AttemptStatusRow(
    long Id, long UserId, string Status, DateTimeOffset DeadlineAt, DateTimeOffset? ProvisionedAt, DateTimeOffset? FinishedAt);

/// <summary>Worker 重启恢复所需的容器会话持久化信息（password_cipher 为密文）。</summary>
public sealed record SandboxContainerSessionRow(
    string Role, string ContainerName, string ContainerId, string NetworkName, string State,
    string? Engine, int? Port, string? PasswordCipher);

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
            SELECT a.id, a.user_id, tv.task_id, a.task_version_id, a.status::text, tv.manifest::text, tv.topology, a.is_trial_run,
                   a.seed, a.derived_params::text, tv.package_object_key
            FROM attempts a JOIN task_versions tv ON tv.id = a.task_version_id
            WHERE a.id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new AttemptProvisionInfo(
            r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetBoolean(7),
            r.GetInt64(8), r.GetString(9), r.GetString(10));
    }

    public async Task<string?> GetAttemptStatusAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT status::text FROM attempts WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        return (string?)await cmd.ExecuteScalarAsync(ct);
    }

    public async Task<(string? Executor, string? Category, bool RequiresFile)> GetFaultAsync(string faultId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT executor, category, requires_file FROM fault_catalog WHERE fault_id = @f", conn);
        cmd.Parameters.AddWithValue("f", faultId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (null, null, false);
        return (r.GetString(0), r.GetString(1), r.GetBoolean(2));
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

    public async Task UpsertContainerAsync(long attemptId, string role, string containerName, string containerId, string networkName, string state, string? engine, int? port, string? passwordCipher, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO attempt_containers (attempt_id, role, container_name, container_id, network_name, state, created_at, engine, port, password_cipher)
            VALUES (@attemptId, @role::container_role, @name, @cid, @network, @state, now(), @engine, @port, @cipher)
            ON CONFLICT (attempt_id, role) DO UPDATE
            SET container_name = EXCLUDED.container_name, container_id = EXCLUDED.container_id,
                network_name = EXCLUDED.network_name, state = EXCLUDED.state, removed_at = NULL,
                engine = COALESCE(EXCLUDED.engine, attempt_containers.engine),
                port = COALESCE(EXCLUDED.port, attempt_containers.port),
                password_cipher = COALESCE(EXCLUDED.password_cipher, attempt_containers.password_cipher)
            """, conn);
        cmd.Parameters.AddWithValue("attemptId", attemptId);
        cmd.Parameters.AddWithValue("role", role);
        cmd.Parameters.AddWithValue("name", containerName);
        cmd.Parameters.AddWithValue("cid", containerId);
        cmd.Parameters.AddWithValue("network", networkName);
        cmd.Parameters.AddWithValue("state", state);
        cmd.Parameters.AddWithValue("engine", (object?)engine ?? DBNull.Value);
        cmd.Parameters.AddWithValue("port", (object?)port ?? DBNull.Value);
        cmd.Parameters.AddWithValue("cipher", (object?)passwordCipher ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Worker 重启恢复：读取尝试仍存活（未 removed）的容器会话所需信息（含加密口令）。</summary>
    public async Task<IReadOnlyList<SandboxContainerSessionRow>> GetContainerSessionRowsAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT role::text, container_name, container_id, network_name, state, engine, port, password_cipher
            FROM attempt_containers
            WHERE attempt_id = @id AND removed_at IS NULL
            ORDER BY role
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        var list = new List<SandboxContainerSessionRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new SandboxContainerSessionRow(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.IsDBNull(6) ? null : r.GetInt32(6),
                r.IsDBNull(7) ? null : r.GetString(7)));
        }
        return list;
    }

    public async Task SetContainerStateAsync(long attemptId, string role, string state, bool removed, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE attempt_containers
            SET state = @state,
                removed_at = CASE WHEN @removed THEN now() ELSE removed_at END,
                password_cipher = CASE WHEN @removed THEN NULL ELSE password_cipher END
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

    // ---- Evaluation（M3）----

    public sealed record EvaluationState(
        string Status, long UserId, string ManifestJson, string DerivedParamsJson, decimal HintPenalty,
        string TruthJson, decimal Completion, bool EvaluationDirty);

    public async Task<EvaluationState?> GetEvaluationStateAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT a.status::text, a.user_id, tv.manifest::text, a.derived_params::text, a.hint_penalty,
                   COALESCE(t.values::text, '{}'), a.completion, a.evaluation_dirty
            FROM attempts a
            JOIN task_versions tv ON tv.id = a.task_version_id
            LEFT JOIN attempt_truth t ON t.attempt_id = a.id
            WHERE a.id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new EvaluationState(
            r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetDecimal(4),
            r.GetString(5), r.GetDecimal(6), r.GetBoolean(7));
    }

    public sealed record CheckpointRow(string Status, string? Detail, string? ActualJson, bool Truncated);

    public async Task<Dictionary<string, CheckpointRow>> GetCheckpointRowsAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT checkpoint_id, status::text, detail, actual::text, truncated
            FROM checkpoint_progress WHERE attempt_id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        var map = new Dictionary<string, CheckpointRow>(StringComparer.Ordinal);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            map[r.GetString(0)] = new CheckpointRow(
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.GetBoolean(4));
        }
        return map;
    }

    public async Task MergeTruthAsync(long attemptId, string truthJson, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO attempt_truth (attempt_id, values, created_at)
            VALUES (@id, @truth::jsonb, now())
            ON CONFLICT (attempt_id) DO UPDATE SET values = attempt_truth.values || EXCLUDED.values
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        cmd.Parameters.AddWithValue("truth", truthJson);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<HashSet<string>> GetHintUsedIdsAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT checkpoint_id FROM hint_usages WHERE attempt_id = @id", conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        var set = new HashSet<string>(StringComparer.Ordinal);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) set.Add(r.GetString(0));
        return set;
    }

    public sealed record CheckpointWrite(
        string CheckpointId, int Seq, string Status, decimal Weight, decimal Contribution,
        string? Detail, string? ActualJson, int DurationMs, bool Truncated, bool HintUsed, string? PreviousStatus);

    /// <summary>
    /// 保存一次判定：evaluation_runs、checkpoint_progress（失败不覆盖由调用方过滤）、attempts.completion，
    /// 100% 时 Active→Completed 并入队 destroy（06 §3.4、§2.2）。
    /// </summary>
    public sealed record SaveEvaluationResult(int Seq, bool CompletedNow);

    public async Task<SaveEvaluationResult> SaveEvaluationAsync(
        long attemptId, string trigger, DateTimeOffset startedAt, DateTimeOffset finishedAt, decimal completion,
        bool partial, string? error, IReadOnlyList<CheckpointWrite> writes, CancellationToken ct)
    {
        var completedNow = false;
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        int seq;
        await using (var run = new NpgsqlCommand("""
            INSERT INTO evaluation_runs (attempt_id, seq, trigger, started_at, finished_at, duration_ms, completion_after, changed_count, partial, error)
            VALUES (@attemptId,
                    COALESCE((SELECT MAX(seq) FROM evaluation_runs WHERE attempt_id = @attemptId), 0) + 1,
                    @trigger::eval_trigger, @startedAt, @finishedAt, @durationMs, @completion, @changed, @partial, @error::text)
            RETURNING seq
            """, conn, tx))
        {
            run.Parameters.AddWithValue("attemptId", attemptId);
            run.Parameters.AddWithValue("trigger", trigger);
            run.Parameters.AddWithValue("startedAt", startedAt);
            run.Parameters.AddWithValue("finishedAt", finishedAt);
            run.Parameters.AddWithValue("durationMs", (int)(finishedAt - startedAt).TotalMilliseconds);
            run.Parameters.AddWithValue("completion", completion);
            run.Parameters.AddWithValue("changed", writes.Count(w => w.PreviousStatus != w.Status));
            run.Parameters.AddWithValue("partial", partial);
            run.Parameters.AddWithValue("error", (object?)error ?? DBNull.Value);
            seq = (int)(await run.ExecuteScalarAsync(ct))!;
        }

        foreach (var w in writes)
        {
            await using var upsert = new NpgsqlCommand("""
                INSERT INTO checkpoint_progress
                    (attempt_id, checkpoint_id, seq, status, weight, hint_used, contribution, actual, detail, duration_ms, truncated, eval_seq, evaluated_at)
                VALUES (@attemptId, @checkpointId, @seq, @status::check_status, @weight, @hintUsed, @contribution,
                        @actual::jsonb, @detail::text, @durationMs, @truncated, @evalSeq, @evaluatedAt)
                ON CONFLICT (attempt_id, checkpoint_id) DO UPDATE SET
                    seq = EXCLUDED.seq,
                    status = EXCLUDED.status,
                    weight = EXCLUDED.weight,
                    hint_used = checkpoint_progress.hint_used OR EXCLUDED.hint_used,
                    contribution = EXCLUDED.contribution,
                    actual = EXCLUDED.actual,
                    detail = EXCLUDED.detail,
                    duration_ms = EXCLUDED.duration_ms,
                    truncated = EXCLUDED.truncated,
                    eval_seq = EXCLUDED.eval_seq,
                    evaluated_at = EXCLUDED.evaluated_at
                """, conn, tx);
            upsert.Parameters.AddWithValue("attemptId", attemptId);
            upsert.Parameters.AddWithValue("checkpointId", w.CheckpointId);
            upsert.Parameters.AddWithValue("seq", w.Seq);
            upsert.Parameters.AddWithValue("status", w.Status);
            upsert.Parameters.AddWithValue("weight", w.Weight);
            upsert.Parameters.AddWithValue("hintUsed", w.HintUsed);
            upsert.Parameters.AddWithValue("contribution", w.Contribution);
            upsert.Parameters.AddWithValue("actual", (object?)w.ActualJson ?? DBNull.Value);
            upsert.Parameters.AddWithValue("detail", (object?)w.Detail ?? DBNull.Value);
            upsert.Parameters.AddWithValue("durationMs", w.DurationMs);
            upsert.Parameters.AddWithValue("truncated", w.Truncated);
            upsert.Parameters.AddWithValue("evalSeq", seq);
            upsert.Parameters.AddWithValue("evaluatedAt", finishedAt);
            await upsert.ExecuteNonQueryAsync(ct);
        }

        if (completion >= 100m)
        {
            // ready 状态也可能直接达成 100%（例如仅需重启服务的故障），同样自动完成
            var prevStatus = "active";
            await using (var prev = new NpgsqlCommand("SELECT status::text FROM attempts WHERE id = @id FOR UPDATE", conn, tx))
            {
                prev.Parameters.AddWithValue("id", attemptId);
                prevStatus = (string?)await prev.ExecuteScalarAsync(ct) ?? "active";
            }
            await using var complete = new NpgsqlCommand("""
                UPDATE attempts
                SET completion = 100, completion_updated_at = @now, updated_at = @now,
                    status = CASE WHEN status IN ('ready'::attempt_status, 'active'::attempt_status) THEN 'completed'::attempt_status ELSE status END,
                    completed_at = CASE WHEN status IN ('ready'::attempt_status, 'active'::attempt_status) THEN @now ELSE completed_at END,
                    finished_at = CASE WHEN status IN ('ready'::attempt_status, 'active'::attempt_status) THEN @now ELSE finished_at END,
                    grace_until_at = CASE WHEN status IN ('ready'::attempt_status, 'active'::attempt_status) THEN @now + interval '10 minutes' ELSE grace_until_at END,
                    deadline_at = CASE WHEN status IN ('ready'::attempt_status, 'active'::attempt_status) THEN @now ELSE deadline_at END,
                    end_reason = CASE WHEN status IN ('ready'::attempt_status, 'active'::attempt_status) THEN 'completed_100' ELSE end_reason END
                WHERE id = @id AND status IN ('ready'::attempt_status, 'active'::attempt_status, 'completed'::attempt_status)
                """, conn, tx);
            complete.Parameters.AddWithValue("id", attemptId);
            complete.Parameters.AddWithValue("now", finishedAt);
            completedNow = await complete.ExecuteNonQueryAsync(ct) > 0;
            await using (var checkStatus = new NpgsqlCommand("SELECT status::text FROM attempts WHERE id = @id", conn, tx))
            {
                checkStatus.Parameters.AddWithValue("id", attemptId);
                completedNow = (string?)await checkStatus.ExecuteScalarAsync(ct) == "completed";
            }
            if (completedNow)
            {
                // 是否刚刚发生 active→completed（避免重复写事件/入队）
                await using var wasActive = new NpgsqlCommand("""
                    SELECT EXISTS(SELECT 1 FROM attempt_events WHERE attempt_id = @id AND to_status = 'completed'::attempt_status)
                    """, conn, tx);
                wasActive.Parameters.AddWithValue("id", attemptId);
                var alreadyCompleted = (bool)(await wasActive.ExecuteScalarAsync(ct))!;
                if (!alreadyCompleted)
                {
                    await using var ev = new NpgsqlCommand("""
                        INSERT INTO attempt_events (attempt_id, occurred_at, from_status, to_status, actor, reason)
                        VALUES (@id, @now, @from::attempt_status, 'completed'::attempt_status, 'evaluator', 'completed_100');
                        INSERT INTO attempt_jobs (attempt_id, job_type, payload, status, priority, attempt_count, max_attempts, available_at, created_at)
                        SELECT @id, 'destroy'::job_type, '{"reason":"completed_100"}'::jsonb, 'pending'::job_status, 200, 0, 3, @now, @now
                        WHERE NOT EXISTS (
                            SELECT 1 FROM attempt_jobs j WHERE j.attempt_id = @id AND j.job_type = 'destroy' AND j.status IN ('pending','leased'));
                        """, conn, tx);
                    ev.Parameters.AddWithValue("id", attemptId);
                    ev.Parameters.AddWithValue("now", finishedAt);
                    ev.Parameters.AddWithValue("from", prevStatus);
                    await ev.ExecuteNonQueryAsync(ct);
                    await using var freeze = new NpgsqlCommand("UPDATE er_models SET is_frozen = true WHERE attempt_id = @id AND NOT is_frozen", conn, tx);
                    freeze.Parameters.AddWithValue("id", attemptId);
                    await freeze.ExecuteNonQueryAsync(ct);
                    // 试运行通过：记录到任务版本（试运行固定种子 0，06 §3）
                    await using var trial = new NpgsqlCommand("""
                        UPDATE task_versions tv
                        SET trial_passed_at = @now, trial_result = jsonb_build_object('completion', 100, 'finishedAt', @now)
                        FROM attempts a
                        WHERE a.id = @id AND a.is_trial_run AND tv.id = a.task_version_id AND tv.trial_passed_at IS NULL
                        """, conn, tx);
                    trial.Parameters.AddWithValue("id", attemptId);
                    trial.Parameters.AddWithValue("now", finishedAt);
                    await trial.ExecuteNonQueryAsync(ct);
                }
                else
                {
                    completedNow = false;
                }
            }
        }
        else
        {
            await using var upd = new NpgsqlCommand("""
                UPDATE attempts SET completion = @completion, completion_updated_at = @now, updated_at = @now
                WHERE id = @id AND status NOT IN ('completed'::attempt_status)
                """, conn, tx);
            upd.Parameters.AddWithValue("id", attemptId);
            upd.Parameters.AddWithValue("completion", completion);
            upd.Parameters.AddWithValue("now", finishedAt);
            await upd.ExecuteNonQueryAsync(ct);
            completedNow = false;
        }

        await using (var trim = new NpgsqlCommand("""
            DELETE FROM evaluation_runs
            WHERE attempt_id = @attemptId AND seq <= (SELECT COALESCE(MAX(seq), 0) - 200 FROM evaluation_runs WHERE attempt_id = @attemptId)
            """, conn, tx))
        {
            trim.Parameters.AddWithValue("attemptId", attemptId);
            await trim.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new SaveEvaluationResult(seq, completedNow);
    }

    /// <summary>判定结束后复查 evaluation_dirty：如为 true 则清零并确保存在 pending evaluate 作业。</summary>
    public async Task<bool> ResetDirtyAndRequeueAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        bool dirty;
        string? status;
        await using (var select = new NpgsqlCommand("SELECT evaluation_dirty, status::text FROM attempts WHERE id = @id FOR UPDATE", conn, tx))
        {
            select.Parameters.AddWithValue("id", attemptId);
            await using var r = await select.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct))
            {
                await tx.RollbackAsync(ct);
                return false;
            }
            dirty = r.GetBoolean(0);
            status = r.GetString(1);
        }
        if (!dirty || status is not ("ready" or "active"))
        {
            if (dirty)
            {
                await using var reset = new NpgsqlCommand("UPDATE attempts SET evaluation_dirty = false WHERE id = @id", conn, tx);
                reset.Parameters.AddWithValue("id", attemptId);
                await reset.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
            return false;
        }
        await using (var reset = new NpgsqlCommand("UPDATE attempts SET evaluation_dirty = false WHERE id = @id", conn, tx))
        {
            reset.Parameters.AddWithValue("id", attemptId);
            await reset.ExecuteNonQueryAsync(ct);
        }
        await using (var job = new NpgsqlCommand("""
            INSERT INTO attempt_jobs (attempt_id, job_type, payload, status, priority, attempt_count, max_attempts, available_at, created_at)
            SELECT @id, 'evaluate'::job_type, '{"trigger":"operation"}'::jsonb, 'pending'::job_status, 50, 0, 3, now(), now()
            WHERE NOT EXISTS (SELECT 1 FROM attempt_jobs j WHERE j.attempt_id = @id AND j.job_type = 'evaluate' AND j.status IN ('pending','leased'))
            """, conn, tx))
        {
            job.Parameters.AddWithValue("id", attemptId);
            await job.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>周期判定（06 §2.1）：对进行中的尝试补齐 pending evaluate（15 秒周期由调用方控制）。</summary>
    /// <summary>Worker 重启恢复（02 §6.3）：查找仍处于活跃状态但沙箱会话已随重启丢失的尝试。</summary>
    public async Task<IReadOnlyList<(long Id, long UserId, string Status)>> GetLostSandboxAttemptsAsync(CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT a.id, a.user_id, a.status::text
            FROM attempts a
            WHERE a.status IN ('provisioning'::attempt_status, 'ready'::attempt_status, 'active'::attempt_status)
              AND EXISTS (
                SELECT 1 FROM attempt_containers c
                WHERE c.attempt_id = a.id AND c.removed_at IS NULL
              )
            ORDER BY a.id
            """, conn);
        var list = new List<(long, long, string)>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add((r.GetInt64(0), r.GetInt64(1), r.GetString(2)));
        }
        return list;
    }

    /// <summary>将丢失沙箱会话的尝试原子地置为 failed(worker_restarted)：写事件、取消未完成作业、标记容器已移除。</summary>
    public async Task<bool> FailLostSandboxAttemptAsync(long attemptId, string reason, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        string? fromStatus;
        await using (var sel = new NpgsqlCommand("SELECT status::text FROM attempts WHERE id = @id FOR UPDATE", conn, tx))
        {
            sel.Parameters.AddWithValue("id", attemptId);
            fromStatus = (string?)await sel.ExecuteScalarAsync(ct);
        }
        if (fromStatus is not ("provisioning" or "ready" or "active"))
        {
            await tx.RollbackAsync(ct);
            return false;
        }
        var now = DateTimeOffset.UtcNow;
        await using (var upd = new NpgsqlCommand("""
            UPDATE attempts
            SET status = 'failed'::attempt_status, end_reason = @reason,
                finished_at = @now, deadline_at = @now, grace_until_at = @now + interval '10 minutes', updated_at = @now
            WHERE id = @id
            """, conn, tx))
        {
            upd.Parameters.AddWithValue("id", attemptId);
            upd.Parameters.AddWithValue("reason", reason);
            upd.Parameters.AddWithValue("now", now);
            await upd.ExecuteNonQueryAsync(ct);
        }
        await using (var ev = new NpgsqlCommand("""
            INSERT INTO attempt_events (attempt_id, occurred_at, from_status, to_status, actor, reason)
            VALUES (@id, @now, @from::attempt_status, 'failed'::attempt_status, 'worker', @reason)
            """, conn, tx))
        {
            ev.Parameters.AddWithValue("id", attemptId);
            ev.Parameters.AddWithValue("now", now);
            ev.Parameters.AddWithValue("from", fromStatus);
            ev.Parameters.AddWithValue("reason", reason);
            await ev.ExecuteNonQueryAsync(ct);
        }
        await using (var jobs = new NpgsqlCommand("""
            UPDATE attempt_jobs
            SET status = 'cancelled'::job_status, finished_at = @now
            WHERE attempt_id = @id AND status IN ('pending'::job_status, 'leased'::job_status)
              AND job_type <> 'destroy'::job_type
            """, conn, tx))
        {
            jobs.Parameters.AddWithValue("id", attemptId);
            jobs.Parameters.AddWithValue("now", now);
            await jobs.ExecuteNonQueryAsync(ct);
        }
        await using (var containers = new NpgsqlCommand("""
            UPDATE attempt_containers SET removed_at = @now, password_cipher = NULL WHERE attempt_id = @id AND removed_at IS NULL
            """, conn, tx))
        {
            containers.Parameters.AddWithValue("id", attemptId);
            containers.Parameters.AddWithValue("now", now);
            await containers.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<int> EnqueuePeriodicEvaluatesAsync(CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO attempt_jobs (attempt_id, job_type, payload, status, priority, attempt_count, max_attempts, available_at, created_at)
            SELECT a.id, 'evaluate'::job_type, '{"trigger":"periodic"}'::jsonb, 'pending'::job_status, 50, 0, 3, now(), now()
            FROM attempts a
            WHERE a.status = 'active'::attempt_status
              AND a.completion < 100
              AND NOT EXISTS (
                  SELECT 1 FROM attempt_jobs j
                  WHERE j.attempt_id = a.id AND j.job_type = 'evaluate' AND j.status IN ('pending','leased'))
            """, conn);
        return await cmd.ExecuteNonQueryAsync(ct);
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

    public async Task<string?> GetLatestErModelJsonAsync(long attemptId, CancellationToken ct)
    {
        await using var conn = Open();
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT model::text FROM er_models WHERE attempt_id = @id ORDER BY version DESC LIMIT 1
            """, conn);
        cmd.Parameters.AddWithValue("id", attemptId);
        return (string?)await cmd.ExecuteScalarAsync(ct);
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
