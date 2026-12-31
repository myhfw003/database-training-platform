using Dtp.Shared.Tasks;
using Dtp.Worker.Executor;
using Microsoft.Extensions.Options;

namespace Dtp.Worker.Orchestration;

/// <summary>04 §6.3 内置拓扑脚本（backend 内嵌，任务包用 builtin:&lt;name&gt; 引用）。</summary>
public static class TopologyScripts
{
    public static readonly IReadOnlySet<string> BuiltinNames = TopologyContract.BuiltinScripts;

    public static string? Get(string name) => name switch
    {
        "mysql-setup-replication" => MySqlSetupReplication,
        "mysql-rebuild-replica" => MySqlRebuildReplica,
        "pg-setup-replication" => PgSetupReplication,
        "pg-reset-standby" => PgResetStandby,
        _ => null,
    };

    /// <summary>写入 /workspace/.dtp/topology/{name}.sh 并在目标容器内以默认用户 bash 执行，非零退出即失败。</summary>
    public static async Task RunAsync(
        DockerSandboxClient docker, SandboxOptions sandbox, long attemptId, SandboxRoleSession session,
        string name, string script, IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct)
    {
        var dir = Path.Combine(SandboxPaths.WorkspaceDir(sandbox.DataDir, attemptId), ".dtp", "topology");
        Directory.CreateDirectory(dir);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        var fileName = name + ".sh";
        await File.WriteAllTextAsync(Path.Combine(dir, fileName), "#!/usr/bin/env bash\nset -euo pipefail\n" + script, ct);
        var cmd = new List<string> { "bash", "/workspace/.dtp/topology/" + fileName };
        cmd.AddRange(args);
        var result = await docker.ExecShellAsync(session.ContainerId, cmd, TimeSpan.FromSeconds(timeoutSeconds), ct);
        if (result.TimedOut || result.ExitCode != 0)
        {
            var tail = result.Output.Length > 800 ? result.Output[^800..] : result.Output;
            throw new InvalidOperationException($"拓扑步骤 {name} 在角色 {session.Role} 上失败（exit={result.ExitCode}, timedOut={result.TimedOut}）：{tail}");
        }
    }

    private const string MySqlSetupReplication = """
        master_ip="$1"; pw="$2"
        export MYSQL_PWD="$pw"
        for i in $(seq 1 60); do mysql -h127.0.0.1 -uroot -e "SELECT 1" >/dev/null 2>&1 && break; sleep 1; done
        # MySQL 8.4 起 SHOW MASTER STATUS 更名为 SHOW BINARY LOG STATUS
        read -r master_file master_pos <<< "$(mysql -h"$master_ip" -uroot -N -e 'SHOW BINARY LOG STATUS' | awk '{print $1, $2}')"
        if [ -z "$master_file" ]; then
          read -r master_file master_pos <<< "$(mysql -h"$master_ip" -uroot -N -e 'SHOW MASTER STATUS' 2>/dev/null | awk '{print $1, $2}')"
        fi
        [ -n "$master_file" ] || { echo "无法读取主库 binlog 位点（主库未开启 binlog？）" >&2; exit 1; }
        mysql -h127.0.0.1 -uroot -e "STOP REPLICA; RESET REPLICA ALL; CHANGE REPLICATION SOURCE TO SOURCE_HOST='$master_ip', SOURCE_PORT=3306, SOURCE_USER='root', SOURCE_PASSWORD='$pw', SOURCE_LOG_FILE='$master_file', SOURCE_LOG_POS=$master_pos, SOURCE_AUTO_POSITION=0, SOURCE_SSL=1, GET_SOURCE_PUBLIC_KEY=1; START REPLICA;"
        for i in $(seq 1 30); do
          status=$(mysql -h127.0.0.1 -uroot -e "SHOW REPLICA STATUS\G")
          io=$(echo "$status" | awk -F': ' '/Replica_IO_Running:/{print $2}' | tr -d ' ')
          sql=$(echo "$status" | awk -F': ' '/Replica_SQL_Running:/{print $2}' | tr -d ' ')
          if [ "$io" = "Yes" ] && [ "$sql" = "Yes" ]; then exit 0; fi
          sleep 1
        done
        echo "$status" | grep -E "Replica_IO_Running:|Replica_SQL_Running:|Last_IO_Error:|Last_SQL_Error:|Source_Host:|Source_Log_File:|Source_SSL_Allowed:|Source_public_key_path:" >&2 || echo "$status" >&2
        exit 1
        """;

    private const string MySqlRebuildReplica = """
        master_ip="$1"; pw="$2"
        export MYSQL_PWD="$pw"
        for i in $(seq 1 60); do mysql -h127.0.0.1 -uroot -e "SELECT 1" >/dev/null 2>&1 && break; sleep 1; done
        tmp=/tmp/dtp-rebuild.sql
        mysqldump -h"$master_ip" -uroot --single-transaction --source-data=2 --databases training > "$tmp"
        master_file=$(grep -m1 -o "SOURCE_LOG_FILE='[^']*'" "$tmp" | cut -d"'" -f2 || true)
        master_pos=$(grep -m1 -o "SOURCE_LOG_POS=[0-9]*" "$tmp" | cut -d= -f2 || true)
        if [ -z "$master_file" ]; then
          read -r master_file master_pos <<< "$(mysql -h"$master_ip" -uroot -N -e 'SHOW BINARY LOG STATUS' | awk '{print $1, $2}')"
        fi
        if [ -z "$master_file" ]; then
          read -r master_file master_pos <<< "$(mysql -h"$master_ip" -uroot -N -e 'SHOW MASTER STATUS' 2>/dev/null | awk '{print $1, $2}')"
        fi
        mysql -h127.0.0.1 -uroot -e "STOP REPLICA; RESET REPLICA ALL; DROP DATABASE IF EXISTS training; CREATE DATABASE training;"
        mysql -h127.0.0.1 -uroot training < "$tmp"
        rm -f "$tmp"
        mysql -h127.0.0.1 -uroot -e "CHANGE REPLICATION SOURCE TO SOURCE_HOST='$master_ip', SOURCE_PORT=3306, SOURCE_USER='root', SOURCE_PASSWORD='$pw', SOURCE_LOG_FILE='$master_file', SOURCE_LOG_POS=$master_pos, SOURCE_AUTO_POSITION=0, SOURCE_SSL=1, GET_SOURCE_PUBLIC_KEY=1; START REPLICA;"
        for i in $(seq 1 30); do
          status=$(mysql -h127.0.0.1 -uroot -e "SHOW REPLICA STATUS\G")
          io=$(echo "$status" | awk -F': ' '/Replica_IO_Running:/{print $2}' | tr -d ' ')
          sql=$(echo "$status" | awk -F': ' '/Replica_SQL_Running:/{print $2}' | tr -d ' ')
          if [ "$io" = "Yes" ] && [ "$sql" = "Yes" ]; then exit 0; fi
          sleep 1
        done
        echo "$status" | grep -E "Replica_IO_Running:|Replica_SQL_Running:|Last_IO_Error:|Last_SQL_Error:|Source_Host:|Source_Log_File:|Source_SSL_Allowed:|Source_public_key_path:" >&2 || echo "$status" >&2
        exit 1
        """;

    private const string PgSetupReplication = """
        data="${PGDATA:-/var/lib/postgresql/data-layer}"
        # 默认 pg_hba.conf 只允许 127.0.0.1 的 replication；需显式放开容器网段
        grep -qE "^host[[:space:]]+replication[[:space:]]+all[[:space:]]+0\.0\.0\.0/0" "$data/pg_hba.conf" || \
          echo "host replication all 0.0.0.0/0 scram-sha-256" >> "$data/pg_hba.conf"
        su postgres -c "psql -At -c 'SELECT pg_reload_conf();'" >/dev/null
        """;

    private const string PgResetStandby = """
        primary_ip="$1"; pw="$2"; primary_port="${3:-5432}"
        data="${PGDATA:-/var/lib/postgresql/data-layer}"
        mkdir -p "$data"
        chown postgres:postgres "$data"
        chmod 700 "$data"
        # 重建场景：从库可能已有 postgres 在运行（甚至已提升为独立实例），先停掉再清空数据目录，否则端口占用/残留进程导致失败
        su postgres -c "pg_ctl -D $data stop -m fast -w -t 20" >/dev/null 2>&1 || true
        su postgres -c "pkill -u postgres -x postgres" >/dev/null 2>&1 || true
        sleep 1
        su postgres -c "rm -rf $data/* /tmp/postgres-standby.log"
        su postgres -c "PGPASSWORD='$pw' pg_basebackup -h $primary_ip -p $primary_port -U postgres -D $data -Fp -Xs -R -P -w"
        if ! su postgres -c "pg_ctl -D $data -l /tmp/postgres-standby.log -w -t 60 -o \"-c listen_addresses='*'\" start"; then
          su postgres -c "cat /tmp/postgres-standby.log" >&2 || true
          exit 1
        fi
        for i in $(seq 1 30); do
          st=$(su postgres -c "psql -At -c \"SELECT status FROM pg_stat_wal_receiver\"" 2>/dev/null || true)
          if [ "$st" = "streaming" ]; then exit 0; fi
          sleep 1
        done
        su postgres -c "cat /tmp/postgres-standby.log" >&2 || true
        exit 1
        """;
}
