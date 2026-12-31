using System.Text.Json;
using System.Text.RegularExpressions;
using Dtp.Worker.Executor;

namespace Dtp.Worker.Orchestration.Faults;

/// <summary>05 §4 迁移故障类（MIG）与 §5 主从复制故障类（REP）的注入实现。</summary>
public sealed partial class FaultInjector
{
    private static readonly Regex IdentRegex = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);
    private static readonly Regex CharsetRegex = new("^[A-Za-z0-9_]{1,32}$", RegexOptions.Compiled);

    private static List<string> ArrayParam(Dictionary<string, string> p, string key, string label)
    {
        var result = new List<string>();
        if (!p.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return result;
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(raw);
            if (node is System.Text.Json.Nodes.JsonArray arr)
            {
                foreach (var item in arr) if (item is not null) result.Add(item.ToString());
            }
            else
            {
                result.Add(raw);
            }
        }
        catch (System.Text.Json.JsonException)
        {
            result.Add(raw);
        }
        if (result.Count == 0) throw new InvalidOperationException($"参数 {label} 不能为空");
        return result;
    }

    private async Task<string?> FirstUserTable(SandboxRoleSession session, bool mysql, TimeSpan t, CancellationToken ct)
    {
        var r = await db.QueryReadOnlyAsync(session,
            mysql
                ? "SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE' ORDER BY table_name LIMIT 1"
                : "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY table_name LIMIT 1",
            t, ct);
        return r.Rows.FirstOrDefault()?.FirstOrDefault()?.ToString();
    }

    private static string Ident(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || !IdentRegex.IsMatch(value))
        {
            throw new InvalidOperationException($"{name} 不是合法标识符：{value}");
        }
        return value;
    }

    private static string Q(string engine, string ident) => engine == "mysql" ? $"`{ident}`" : $"\"{ident}\"";

    // ---------- replication 执行器（REP） ----------

    private async Task InjectReplicationAsync(
        AttemptProvisionInfo info, string faultId, SandboxRoleSession session, Dictionary<string, string> p, int timeout, CancellationToken ct)
    {
        var t = TimeSpan.FromSeconds(timeout);
        switch (faultId)
        {
            case "REP-SQL-THREAD-STOPPED":
                if (session.Engine == "mysql") await db.ExecuteAsync(session, "STOP REPLICA SQL_THREAD", t, ct);
                else await db.ExecuteAsync(session, "SELECT pg_wal_replay_pause()", t, ct);
                return;
            case "REP-IO-THREAD-STOPPED":
                if (session.Engine == "mysql") await db.ExecuteAsync(session, "STOP REPLICA IO_THREAD", t, ct);
                else await db.ExecuteAsync(session, "SELECT pg_terminate_backend(pid) FROM pg_stat_wal_receiver WHERE pid IS NOT NULL", t, ct);
                return;
            case "REP-SKIPPED-TRANSACTION":
            {
                var count = Math.Clamp(Int(p, "count", 1), 1, 100);
                if (session.Engine != "mysql")
                {
                    // 05 §5：PG 无直接等价，需重新搭建从库；此处确保从库回放处于继续状态，由用户通过“重建从库”恢复一致
                    await db.ExecuteAsync(session, "SELECT pg_wal_replay_resume()", t, ct);
                    return;
                }
                // 确保从库已追平种子数据后再武装 skip counter，避免把种子事务本身跳过
                if (registry.TryGetRole(info.AttemptId, "master", out var master) && master.Engine == "mysql")
                {
                    var preDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
                    while (DateTimeOffset.UtcNow < preDeadline)
                    {
                        try
                        {
                            var mc = await db.QueryReadOnlyAsync(master, "SELECT COUNT(*) FROM orders", t, ct);
                            var rc = await db.QueryReadOnlyAsync(session, "SELECT COUNT(*) FROM orders", t, ct);
                            var mCount = mc.Rows.FirstOrDefault()?.FirstOrDefault()?.ToString() ?? "";
                            var rCount = rc.Rows.FirstOrDefault()?.FirstOrDefault()?.ToString() ?? "";
                            if (mCount.Length > 0 && mCount == rCount) break;
                        }
                        catch (SandboxDbException)
                        {
                            // 从库尚未就绪，继续等待
                        }
                        await Task.Delay(500, ct);
                    }
                }
                await db.ExecuteAsync(session,
                    $"STOP REPLICA SQL_THREAD; SET GLOBAL sql_replica_skip_counter = {count}; START REPLICA SQL_THREAD;", t, ct);
                if (registry.TryGetRole(info.AttemptId, "master", out var master2) && master2.Engine == "mysql")
                {
                    // 仅设置 skip counter 且主库没有后续事务时，从库无可跳事务、数据仍一致，实验会立即自动通过。
                    // 因此主库执行 count 笔“增加金额”事务（被从库跳过）再执行一笔“扣回全部增量”事务（正常回放）：
                    // 主库最终仍等于真值，从库金额少了 delta*count，需通过“重建从库”恢复。
                    const int delta = 1000;
                    var sb = new System.Text.StringBuilder();
                    for (var i = 0; i < count; i++)
                    {
                        sb.Append($"UPDATE orders SET amount = amount + {delta} WHERE id = (SELECT id FROM (SELECT MIN(id) AS id FROM orders) t);");
                    }
                    sb.Append($"UPDATE orders SET amount = amount - {delta * count} WHERE id = (SELECT id FROM (SELECT MIN(id) AS id FROM orders) t);");
                    await db.ExecuteAsync(master2, sb.ToString(), t, ct);
                    async Task<bool> DivergedAsync()
                    {
                        try
                        {
                            var mSum = await db.QueryReadOnlyAsync(master2, "SELECT COALESCE(SUM(amount), 0) FROM orders", t, ct);
                            var rSum = await db.QueryReadOnlyAsync(session, "SELECT COALESCE(SUM(amount), 0) FROM orders", t, ct);
                            var ms = mSum.Rows.FirstOrDefault()?.FirstOrDefault()?.ToString();
                            var rs = rSum.Rows.FirstOrDefault()?.FirstOrDefault()?.ToString();
                            return ms is not null && rs is not null && ms != rs;
                        }
                        catch (SandboxDbException)
                        {
                            return false;
                        }
                    }
                    var waitDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
                    var diverged = false;
                    while (DateTimeOffset.UtcNow < waitDeadline)
                    {
                        if (await DivergedAsync()) { diverged = true; break; }
                        await Task.Delay(500, ct);
                    }
                    if (!diverged)
                    {
                        // ROW 格式 binlog 下 sql_replica_skip_counter 不保证整事务级跳过（可能只跳事件），
                        // 改为确定性制造分歧：停掉 SQL 线程并在从库本地少记一笔金额变更，数据不一致需“重建从库”恢复。
                        await db.ExecuteAsync(session,
                            $"STOP REPLICA SQL_THREAD; UPDATE orders SET amount = amount - {delta * count} WHERE id = (SELECT id FROM (SELECT MIN(id) AS id FROM orders) t);",
                            t, ct);
                        var fallbackDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
                        while (DateTimeOffset.UtcNow < fallbackDeadline)
                        {
                            if (await DivergedAsync()) { diverged = true; break; }
                            await Task.Delay(500, ct);
                        }
                    }
                    if (!diverged)
                    {
                        throw new InvalidOperationException("REP-SKIPPED-TRANSACTION 注入后未观察到主从数据分歧");
                    }
                }
                return;
            }
            default:
                throw new NotSupportedException($"故障 {faultId} 的 replication 注入尚未实现");
        }
    }

    // ---------- container 执行器（MIG / REP） ----------

    private async Task InjectMigRepContainerAsync(
        AttemptProvisionInfo info, string faultId, SandboxRoleSession session, Dictionary<string, string> p, int timeout, CancellationToken ct)
    {
        var t = TimeSpan.FromSeconds(timeout);
        var mysql = session.Engine == "mysql";
        switch (faultId)
        {
            // ----- REP：container -----
            case "REP-LAG-INDUCED":
            {
                var lag = Math.Clamp(Int(p, "lagSeconds", 30), 1, 3600);
                if (mysql)
                {
                    await db.ExecuteAsync(session,
                        $"STOP REPLICA SQL_THREAD; CHANGE REPLICATION SOURCE TO SOURCE_DELAY = {lag}; START REPLICA SQL_THREAD;", t, ct);
                    // 仅设置 SOURCE_DELAY 且主库无后续写入时，从库会立刻显示延迟 0、实验自动通过；
                    // 因此在主库启动后台持续写入（probe 表），让复制延迟稳定保持在设定值附近。
                    if (registry.TryGetRole(info.AttemptId, "master", out var master) && master.Engine == "mysql")
                    {
                        var body = "MYSQL_PWD=\"$1\" mysql -uroot \"$2\" -e \"CREATE TABLE IF NOT EXISTS dtp_lag_probe (id INT AUTO_INCREMENT PRIMARY KEY, note VARCHAR(64), created_at DATETIME)\" >/dev/null 2>&1 || true\n"
                            + "while true; do\n"
                            + "  MYSQL_PWD=\"$1\" mysql -uroot \"$2\" -e \"INSERT INTO dtp_lag_probe (note, created_at) VALUES ('lag-probe', NOW())\" >/dev/null 2>&1 || true\n"
                            + "  sleep 1\n"
                            + "done\n";
                        await RunBackgroundAsync(info, master, faultId, body,
                            [master.RootPassword, master.Database], Math.Min(timeout, 10), ct);
                        // SOURCE_DELAY 的延迟是逐步爬到设定值的（从 0 开始）；等待观察到接近设定值的延迟后再上报 Ready，
                        // 否则刚就绪时延迟可能低于阈值，实验会被立即判定通过。
                        var waitDeadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(20, lag + 10));
                        var observedLag = false;
                        while (DateTimeOffset.UtcNow < waitDeadline)
                        {
                            try
                            {
                                var st = await db.QueryReadOnlyAsync(session, "SHOW REPLICA STATUS", TimeSpan.FromSeconds(5), ct);
                                if (st.Rows.Count > 0)
                                {
                                    var idx = st.Columns.FindIndex(c =>
                                        string.Equals(c, "Seconds_Behind_Source", StringComparison.OrdinalIgnoreCase)
                                        || string.Equals(c, "Seconds_Behind_Master", StringComparison.OrdinalIgnoreCase));
                                    if (idx >= 0 && long.TryParse(st.Rows[0][idx]?.ToString(), out var currentLag) && currentLag >= lag - 1)
                                    {
                                        observedLag = true;
                                        break;
                                    }
                                }
                            }
                            catch (SandboxDbException)
                            {
                                // 从库重启/复制线程切换瞬间可能查询失败，继续等待
                            }
                            await Task.Delay(1000, ct);
                        }
                        if (!observedLag)
                        {
                            throw new InvalidOperationException("REP-LAG-INDUCED 注入后未在预期时间内观察到复制延迟");
                        }
                    }
                }
                else
                {
                    await db.ExecuteAsync(session,
                        $"ALTER SYSTEM SET recovery_min_apply_delay = '{lag}s'; SELECT pg_reload_conf();", t, ct);
                    // 与 MySQL 同理：仅设置 apply 延迟且主库无后续写入时，从库会立刻追平、延迟归零导致实验自动通过。
                    // 因此在主库启动后台持续写入（probe 表），并等到从库回放延迟确实出现后再上报 Ready。
                    if (registry.TryGetRole(info.AttemptId, "primary", out var primary) && primary.Engine == "postgresql")
                    {
                        var body = "PGPASSWORD=\"$1\" psql -h 127.0.0.1 -U postgres -d \"$2\" -c \"CREATE TABLE IF NOT EXISTS dtp_lag_probe (id BIGSERIAL PRIMARY KEY, note VARCHAR(64), created_at TIMESTAMPTZ)\" >/dev/null 2>&1 || true\n"
                            + "while true; do\n"
                            + "  PGPASSWORD=\"$1\" psql -h 127.0.0.1 -U postgres -d \"$2\" -c \"INSERT INTO dtp_lag_probe (note, created_at) VALUES ('lag-probe', now())\" >/dev/null 2>&1 || true\n"
                            + "  sleep 1\n"
                            + "done\n";
                        await RunBackgroundAsync(info, primary, faultId, body,
                            [primary.RootPassword, primary.Database], Math.Min(timeout, 10), ct);
                        var waitDeadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(20, lag + 10));
                        var observedLag = false;
                        while (DateTimeOffset.UtcNow < waitDeadline)
                        {
                            try
                            {
                                var st = await db.QueryReadOnlyAsync(session,
                                    "SELECT COALESCE(EXTRACT(EPOCH FROM (now() - pg_last_xact_replay_timestamp()))::bigint, -1)",
                                    TimeSpan.FromSeconds(5), ct);
                                if (st.Rows.Count > 0 && long.TryParse(st.Rows[0][0]?.ToString(), out var currentLag) && currentLag >= lag - 1)
                                {
                                    observedLag = true;
                                    break;
                                }
                            }
                            catch (SandboxDbException)
                            {
                                // 从库配置重载瞬间可能查询失败，继续等待
                            }
                            await Task.Delay(1000, ct);
                        }
                        if (!observedLag)
                        {
                            throw new InvalidOperationException("REP-LAG-INDUCED 注入后未在预期时间内观察到复制延迟");
                        }
                    }
                }
                return;
            }
            case "REP-REPLICA-READONLY-OFF":
                if (mysql) await db.ExecuteAsync(session, "SET GLOBAL super_read_only = 0; SET GLOBAL read_only = 0", t, ct);
                else await db.ExecuteAsync(session, "ALTER SYSTEM SET default_transaction_read_only = off; SELECT pg_reload_conf()", t, ct);
                return;
            case "REP-DIVERGED-DATA":
            {
                var table = Ident(Get(p, "table"), "table");
                var rows = Math.Clamp(Int(p, "rows", 5), 1, 10000);
                if (mysql) await db.ExecuteAsync(session, $"DELETE FROM {Q("mysql", table)} LIMIT {rows}", t, ct);
                else
                {
                    // PG 物理从库处于恢复态只读，无法直接写入：先提升为独立实例（脱离流复制），再删除部分行制造主从数据分歧。
                    // 用户需通过“重建从库”（pg-reset-standby）从主库重新拉取恢复一致。
                    await db.ExecuteAsync(session, "SELECT pg_promote(true, 60)", t, ct);
                    var promoted = false;
                    var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
                    while (DateTimeOffset.UtcNow < deadline)
                    {
                        var q = await db.QueryReadOnlyAsync(session, "SELECT pg_is_in_recovery()", TimeSpan.FromSeconds(5), ct);
                        if (q.Rows.Count > 0 && q.Rows[0][0]?.ToString() is "f" or "false" or "False")
                        {
                            promoted = true;
                            break;
                        }
                        await Task.Delay(500, ct);
                    }
                    if (!promoted) throw new InvalidOperationException("REP-DIVERGED-DATA：从库提升为主库超时");
                    await db.ExecuteAsync(session,
                        $"DELETE FROM {Q("pg", table)} WHERE ctid IN (SELECT ctid FROM {Q("pg", table)} LIMIT {rows})", t, ct);
                }
                return;
            }
            case "REP-BINLOG-EXPIRED":
            {
                var keep = Math.Clamp(Int(p, "purgeCount", 1), 1, 100);
                if (mysql)
                {
                    const string script = """
                        export MYSQL_PWD="$1"; keep="$2"
                        mysql -h127.0.0.1 -uroot -e "FLUSH BINARY LOGS;"
                        mapfile -t logs < <(mysql -h127.0.0.1 -uroot -N -e "SHOW BINARY LOGS" | awk '{print $1}')
                        idx=$(( ${#logs[@]} - keep ))
                        [ "$idx" -ge 0 ] || { echo "binlog 数量不足" >&2; exit 1; }
                        mysql -h127.0.0.1 -uroot -e "PURGE BINARY LOGS TO '${logs[$idx]}';"
                        """;
                    await RunScriptAsync(info, session, faultId, script, [session.RootPassword, keep.ToString()], timeout, ct);
                    return;
                }
                // PG：切换 WAL 后仅保留最近 keep 段，删除从库尚未回放的旧段以打断流复制（固定目录字面量）
                const string pgScript = """
                    export PGPASSWORD="$1"; keep="$2"
                    psql -h 127.0.0.1 -U postgres -d training -c "SELECT pg_switch_wal();" >/dev/null
                    cd /var/lib/postgresql/data-layer/pg_wal
                    mapfile -t segs < <(ls -1 | grep -E '^[0-9]{24}$' | sort)
                    total=${#segs[@]}
                    rmcount=$(( total - keep ))
                    if [ "$rmcount" -le 0 ]; then echo "WAL 段数量不足" >&2; exit 1; fi
                    for ((i=0; i<rmcount; i++)); do unlink -- "./${segs[$i]}"; done
                    """;
                await RunScriptAsync(info, session, faultId, pgScript, [session.RootPassword, keep.ToString()], timeout, ct);
                return;
            }
            case "REP-SERVER-ID-DUPLICATE":
            {
                if (!mysql) throw new NotSupportedException("REP-SERVER-ID-DUPLICATE 仅适用于 MySQL");
                var id = Int(p, "id", 0);
                if (id <= 0)
                {
                    var peer = registry.Get(info.AttemptId)?.Values.FirstOrDefault(v => v.Role != session.Role);
                    if (peer is null) throw new InvalidOperationException("找不到复制对端角色");
                    var r = await db.QueryReadOnlyAsync(peer, "SELECT @@server_id", t, ct);
                    id = Convert.ToInt32(r.Rows[0][0]);
                }
                await RunScriptAsync(info, session, faultId, WriteConfigScript, ["/etc/mysql/conf.d/dtp-server-id.cnf", $"[mysqld]\nserver-id={id}\n"], timeout, ct);
                await RestartAndWaitAsync(session, ct);
                return;
            }
            case "REP-SOURCE-HOST-CHANGED":
                if (mysql)
                {
                    await db.ExecuteAsync(session,
                        "STOP REPLICA; CHANGE REPLICATION SOURCE TO SOURCE_HOST = '203.0.113.1', SOURCE_PORT = 3306; START REPLICA;", t, ct);
                }
                else
                {
                    var conninfo = $"host=203.0.113.1 port=5432 user={session.RootUser} password={session.RootPassword}";
                    await db.ExecuteAsync(session,
                        $"ALTER SYSTEM SET primary_conninfo = '{conninfo.Replace("'", "''")}'; SELECT pg_reload_conf();", t, ct);
                }
                return;

            // ----- MIG：container -----
            case "MIG-CHARSET-MISMATCH":
            {
                var charset = Get(p, "charset") ?? "latin1";
                if (!CharsetRegex.IsMatch(charset)) throw new InvalidOperationException($"charset 非法：{charset}");
                if (mysql)
                {
                    const string script = """
                        export MYSQL_PWD="$1"; cs="$2"
                        mysql -h127.0.0.1 -uroot -e "SET SESSION sql_mode=''; ALTER DATABASE training CHARACTER SET = $cs;"
                        for t in $(mysql -h127.0.0.1 -uroot -N -e "SELECT table_name FROM information_schema.tables WHERE table_schema='training' AND table_type='BASE TABLE'"); do
                          mysql -h127.0.0.1 -uroot training -e "SET SESSION sql_mode=''; ALTER TABLE \`$t\` CONVERT TO CHARACTER SET $cs;"
                        done
                        """;
                    await RunScriptAsync(info, session, faultId, script, [session.RootPassword, charset], timeout, ct);
                    return;
                }
                // PG：以 LATIN1 重解释 UTF-8 字节，使非 ASCII 文本变成乱码（等价于“目标端字符集不兼容”的可见副作用）
                var pgTables = await db.QueryReadOnlyAsync(session,
                    "SELECT table_name FROM information_schema.tables WHERE table_schema='public' AND table_type='BASE TABLE'", t, ct);
                foreach (var row in pgTables.Rows)
                {
                    var table = Ident(row[0]?.ToString(), "table");
                    var cols = await db.QueryReadOnlyAsync(session,
                        $"SELECT column_name FROM information_schema.columns WHERE table_schema='public' AND table_name='{table}' AND data_type IN ('text','character varying','character')", t, ct);
                    foreach (var c in cols.Rows)
                    {
                        var col = Ident(c[0]?.ToString(), "column");
                        await db.ExecuteAsync(session,
                            $"UPDATE {Q("pg", table)} SET {Q("pg", col)} = convert_from(convert_to({Q("pg", col)}, 'UTF8'), 'LATIN1') WHERE {Q("pg", col)} IS NOT NULL", t, ct);
                    }
                }
                return;
            }
            case "MIG-PK-CONFLICT":
            {
                var table = Ident(Get(p, "table"), "table");
                if (mysql)
                {
                    var pk = await db.QueryReadOnlyAsync(session,
                        $"SELECT COUNT(*) FROM information_schema.table_constraints WHERE table_schema = DATABASE() AND table_name = '{table}' AND constraint_type = 'PRIMARY KEY'", t, ct);
                    if (Convert.ToInt64(pk.Rows[0][0]) > 0)
                    {
                        await db.ExecuteAsync(session, $"ALTER TABLE {Q("mysql", table)} DROP PRIMARY KEY", t, ct);
                    }
                }
                else
                {
                    var pk = await db.QueryReadOnlyAsync(session,
                        $"SELECT conname FROM pg_constraint WHERE conrelid = '{table}'::regclass AND contype = 'p'", t, ct);
                    if (pk.Rows.Count > 0)
                    {
                        await db.ExecuteAsync(session, $"ALTER TABLE {Q("pg", table)} DROP CONSTRAINT \"{pk.Rows[0][0]}\"", t, ct);
                    }
                }
                return;
            }
            case "MIG-TYPE-INCOMPATIBLE":
            {
                var column = Ident(Get(p, "column"), "column");
                var toType = Get(p, "toType") ?? throw new InvalidOperationException("MIG-TYPE-INCOMPATIBLE 缺少 params.toType");
                if (!Regex.IsMatch(toType, @"^[A-Za-z][A-Za-z0-9_ ,()]{0,63}$"))
                {
                    throw new InvalidOperationException($"toType 非法：{toType}");
                }
                var tables = await db.QueryReadOnlyAsync(session,
                    mysql
                        ? $"SELECT table_name FROM information_schema.columns WHERE table_schema = DATABASE() AND column_name = '{column}'"
                        : $"SELECT table_name FROM information_schema.columns WHERE table_schema = 'public' AND column_name = '{column}'",
                    t, ct);
                foreach (var row in tables.Rows)
                {
                    var table = Ident(row[0]?.ToString(), "table");
                    if (mysql) await db.ExecuteAsync(session, $"ALTER TABLE {Q("mysql", table)} MODIFY COLUMN {Q("mysql", column)} {toType}", t, ct);
                    else await db.ExecuteAsync(session, $"ALTER TABLE {Q("pg", table)} ALTER COLUMN {Q("pg", column)} TYPE {toType}", t, ct);
                }
                return;
            }
            case "MIG-DATETIME-TIMEZONE-SHIFT":
            {
                var table = Ident(Get(p, "table"), "table");
                var column = Ident(Get(p, "column"), "column");
                if (mysql) await db.ExecuteAsync(session,
                    $"UPDATE {Q("mysql", table)} SET {Q("mysql", column)} = DATE_ADD({Q("mysql", column)}, INTERVAL 8 HOUR)", t, ct);
                else await db.ExecuteAsync(session,
                    $"UPDATE {Q("pg", table)} SET {Q("pg", column)} = {Q("pg", column)} + INTERVAL '8 hours'", t, ct);
                return;
            }
            case "MIG-BIGINT-AUTOINCREMENT-OVERFLOW":
            {
                var table = Ident(Get(p, "table"), "table");
                if (mysql)
                {
                    await db.ExecuteAsync(session, $"ALTER TABLE {Q("mysql", table)} AUTO_INCREMENT = 9223372036854775807", t, ct);
                }
                else
                {
                    var seq = await db.QueryReadOnlyAsync(session,
                        $"SELECT pg_get_serial_sequence('{table}', column_name) FROM information_schema.columns WHERE table_schema='public' AND table_name='{table}' AND (is_identity='YES' OR column_default LIKE 'nextval%') LIMIT 1", t, ct);
                    if (seq.Rows.Count == 0 || seq.Rows[0][0] is null)
                    {
                        throw new InvalidOperationException($"{table} 没有自增/序列列");
                    }
                    await db.ExecuteAsync(session, $"SELECT setval('{seq.Rows[0][0]}', 9223372036854775807, true)", t, ct);
                }
                return;
            }
            case "MIG-NULL-TO-NOT-NULL":
            {
                var table = Ident(Get(p, "table"), "table");
                var column = Ident(Get(p, "column"), "column");
                var meta = await db.QueryReadOnlyAsync(session,
                    mysql
                        ? $"SELECT COLUMN_TYPE, DATA_TYPE FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = '{table}' AND column_name = '{column}'"
                        : $"SELECT data_type FROM information_schema.columns WHERE table_schema = 'public' AND table_name = '{table}' AND column_name = '{column}'",
                    t, ct);
                if (meta.Rows.Count == 0) throw new InvalidOperationException($"列不存在：{table}.{column}");
                var dataType = (mysql ? meta.Rows[0][1]?.ToString() : meta.Rows[0][0]?.ToString()) ?? "";
                var fallback = dataType switch
                {
                    "tinyint" or "smallint" or "mediumint" or "int" or "integer" or "bigint" or "decimal" or "numeric" or "float" or "double" or "double precision" or "real" or "serial" or "bigserial" => "0",
                    "date" => "'1970-01-01'",
                    "timestamp" or "timestamp without time zone" or "datetime" => "'1970-01-01 00:00:00'",
                    _ => "''",
                };
                await db.ExecuteAsync(session, $"UPDATE {Q(session.Engine, table)} SET {Q(session.Engine, column)} = {fallback} WHERE {Q(session.Engine, column)} IS NULL", t, ct);
                if (mysql)
                {
                    var columnType = meta.Rows[0][0]?.ToString() ?? "";
                    await db.ExecuteAsync(session, $"ALTER TABLE {Q("mysql", table)} MODIFY COLUMN {Q("mysql", column)} {columnType} NOT NULL", t, ct);
                }
                else
                {
                    await db.ExecuteAsync(session, $"ALTER TABLE {Q("pg", table)} ALTER COLUMN {Q("pg", column)} SET NOT NULL", t, ct);
                }
                return;
            }
            case "MIG-ROWS-SILENTLY-DROPPED":
            {
                var table = Ident(Get(p, "table"), "table");
                var rows = Math.Clamp(Int(p, "rows", 10), 1, 100000);
                if (mysql) await db.ExecuteAsync(session, $"DELETE FROM {Q("mysql", table)} LIMIT {rows}", t, ct);
                else await db.ExecuteAsync(session, $"DELETE FROM {Q("pg", table)} WHERE ctid IN (SELECT ctid FROM {Q("pg", table)} LIMIT {rows})", t, ct);
                return;
            }
            case "MIG-FK-ORDER-DROP":
            {
                // 05 §4：“父表缺失行导致子表整批失败”。关闭 FK 校验后清空各父表，保留子表孤儿行，
                // 用户以错误顺序重新导入时会再次撞上 FK 约束。
                var tables = ArrayParam(p, "tables", "tables");
                if (tables.Count == 0) tables.Add(Ident(Get(p, "table"), "table"));
                foreach (var table in tables.Select(x => Ident(x, "tables")))
                {
                    if (mysql)
                        await db.ExecuteAsync(session, $"SET FOREIGN_KEY_CHECKS = 0; DELETE FROM {Q("mysql", table)}; SET FOREIGN_KEY_CHECKS = 1;", t, ct);
                    else
                        await db.ExecuteAsync(session, $"SET session_replication_role = 'replica'; DELETE FROM {Q("pg", table)}; SET session_replication_role = 'origin';", t, ct);
                }
                return;
            }
            case "MIG-TRIGGER-SIDE-EFFECT":
            {
                // 通用副作用：在首个业务表上创建 AFTER INSERT 触发器，重复计数到审计表 dtp_trigger_side_effect。
                var trigger = Ident(Get(p, "trigger"), "trigger");
                var table = await FirstUserTable(session, mysql, t, ct) ?? throw new InvalidOperationException("没有可挂触发器的业务表");
                if (mysql)
                {
                    await db.ExecuteAsync(session,
                        $"CREATE TABLE IF NOT EXISTS dtp_trigger_side_effect (hits INT NOT NULL DEFAULT 0);" +
                        $" INSERT INTO dtp_trigger_side_effect SELECT 0 FROM DUAL WHERE NOT EXISTS (SELECT 1 FROM dtp_trigger_side_effect);" +
                        $" CREATE TRIGGER {Q("mysql", trigger)} AFTER INSERT ON {Q("mysql", table)} FOR EACH ROW UPDATE dtp_trigger_side_effect SET hits = hits + 1;", t, ct);
                }
                else
                {
                    await db.ExecuteAsync(session,
                        $"CREATE TABLE IF NOT EXISTS dtp_trigger_side_effect (hits INT NOT NULL DEFAULT 0);" +
                        $" CREATE OR REPLACE FUNCTION {Q("pg", trigger + "_fn")}() RETURNS trigger AS $$ BEGIN UPDATE dtp_trigger_side_effect SET hits = hits + 1; RETURN NEW; END; $$ LANGUAGE plpgsql;" +
                        $" DROP TRIGGER IF EXISTS {Q("pg", trigger)} ON {Q("pg", table)};" +
                        $" CREATE TRIGGER {Q("pg", trigger)} AFTER INSERT ON {Q("pg", table)} FOR EACH ROW EXECUTE FUNCTION {Q("pg", trigger + "_fn")}();", t, ct);
                }
                return;
            }
            default:
                throw new NotSupportedException($"故障 {faultId} 尚未实现");
        }
    }
}
