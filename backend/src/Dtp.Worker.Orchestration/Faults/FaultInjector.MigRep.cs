using System.Text.Json;
using System.Text.RegularExpressions;
using Dtp.Worker.Executor;

namespace Dtp.Worker.Orchestration.Faults;

/// <summary>05 §4 迁移故障类（MIG）与 §5 主从复制故障类（REP）的注入实现。</summary>
public sealed partial class FaultInjector
{
    private static readonly Regex IdentRegex = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);
    private static readonly Regex CharsetRegex = new("^[A-Za-z0-9_]{1,32}$", RegexOptions.Compiled);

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
                    throw new NotSupportedException("REP-SKIPPED-TRANSACTION 在 PostgreSQL 上无等价操作（需重新搭建从库）");
                }
                await db.ExecuteAsync(session,
                    $"STOP REPLICA SQL_THREAD; SET GLOBAL sql_replica_skip_counter = {count}; START REPLICA SQL_THREAD;", t, ct);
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
                }
                else
                {
                    await db.ExecuteAsync(session,
                        $"ALTER SYSTEM SET recovery_min_apply_delay = '{lag}s'; SELECT pg_reload_conf();", t, ct);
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
                else await db.ExecuteAsync(session,
                    $"DELETE FROM {Q("pg", table)} WHERE ctid IN (SELECT ctid FROM {Q("pg", table)} LIMIT {rows})", t, ct);
                return;
            }
            case "REP-BINLOG-EXPIRED":
            {
                if (!mysql) throw new NotSupportedException("REP-BINLOG-EXPIRED 的 PostgreSQL 实现需清理 WAL 归档，暂未支持");
                var keep = Math.Clamp(Int(p, "purgeCount", 1), 1, 100);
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
                if (!mysql) throw new NotSupportedException("MIG-CHARSET-MISMATCH 在 PostgreSQL 目标端需以 SQL_ASCII 重建实例，暂未支持");
                var charset = Get(p, "charset") ?? "latin1";
                if (!CharsetRegex.IsMatch(charset)) throw new InvalidOperationException($"charset 非法：{charset}");
                const string script = """
                    export MYSQL_PWD="$1"; cs="$2"
                    mysql -h127.0.0.1 -uroot -e "ALTER DATABASE training CHARACTER SET = $cs;"
                    for t in $(mysql -h127.0.0.1 -uroot -N -e "SELECT table_name FROM information_schema.tables WHERE table_schema='training' AND table_type='BASE TABLE'"); do
                      mysql -h127.0.0.1 -uroot training -e "ALTER TABLE \`$t\` CONVERT TO CHARACTER SET $cs;"
                    done
                    """;
                await RunScriptAsync(info, session, faultId, script, [session.RootPassword, charset], timeout, ct);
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
                throw new NotSupportedException("MIG-FK-ORDER-DROP 依赖任务包的具体表结构，暂未提供通用实现");
            case "MIG-TRIGGER-SIDE-EFFECT":
                throw new NotSupportedException("MIG-TRIGGER-SIDE-EFFECT 依赖任务包的具体触发器定义，暂未提供通用实现");
            default:
                throw new NotSupportedException($"故障 {faultId} 尚未实现");
        }
    }
}
