using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dtp.Shared.Tasks;
using Dtp.Worker.Executor;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dtp.Worker.Orchestration.Faults;

/// <summary>
/// 故障注入执行器（05 §1）：在 seed 之后、上报 ready 之前按 injections 数组顺序执行；任何一步非零退出/超时都抛异常，
/// 由编排层将 attempt 置为 Failed（05 §1.2：不允许可忽略失败）。
/// M4 覆盖 BIZ（sql）与 OPS（container/control）；MIG/REP 与 OPS-DATA-DIR-CORRUPT 在 M5 补齐。
/// </summary>
public sealed partial class FaultInjector(
    WorkerStore store,
    SandboxDbClient db,
    DockerSandboxClient docker,
    SandboxRegistry registry,
    IOptions<SandboxOptions> sandboxOptions,
    ILogger<FaultInjector> logger)
{
    private readonly SandboxOptions _sandbox = sandboxOptions.Value;

    private const string MySqlDataDir = "/var/lib/mysql-data";
    private const string PgDataDir = "/var/lib/postgresql/data-layer";

    public async Task InjectAsync(
        AttemptProvisionInfo info, JsonElement manifest, JsonObject parameters, string? packageRoot, CancellationToken ct)
    {
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("injections", out var injections)
            || injections.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var inj in injections.EnumerateArray())
        {
            if (inj.ValueKind != JsonValueKind.Object) continue;
            var faultId = Str(inj, "faultId");
            if (string.IsNullOrWhiteSpace(faultId)) throw new InvalidOperationException("injections 条目缺少 faultId");
            var at = Str(inj, "at");
            if (at is not null && at != "prep")
            {
                throw new NotSupportedException($"故障注入时机 {at} 不支持，第一版仅支持 at: prep");
            }
            var role = Str(inj, "role") ?? "primary";
            if (!registry.TryGetRole(info.AttemptId, role, out var session))
            {
                throw new InvalidOperationException($"故障 {faultId} 引用未知角色：{role}");
            }

            var (executor, _, requiresFile) = await store.GetFaultAsync(faultId, ct);
            if (executor is null) throw new InvalidOperationException($"故障类型未在平台目录注册：{faultId}");

            var timeout = Math.Clamp(Int(inj, "timeoutSeconds", 30), 1, 120);
            var p = ReadParams(inj, parameters);

            logger.LogInformation("attempt {AttemptId} inject fault {FaultId} executor={Executor} role={Role}", info.AttemptId, faultId, executor, role);
            switch (executor)
            {
                case "sql":
                    await InjectSqlAsync(info, inj, faultId, requiresFile, parameters, packageRoot, session, timeout, ct);
                    break;
                case "container":
                    await InjectContainerAsync(info, inj, faultId, requiresFile, parameters, packageRoot, session, p, timeout, ct);
                    break;
                case "control":
                    await InjectControlAsync(info, faultId, session, p, timeout, ct);
                    break;
                case "replication":
                    await InjectReplicationAsync(info, faultId, session, p, timeout, ct);
                    break;
                default:
                    throw new NotSupportedException($"故障 {faultId} 的执行器 {executor} 在 M4 尚未实现（随 M5 复制/迁移拓扑接入）");
            }
            logger.LogInformation("attempt {AttemptId} fault {FaultId} injected", info.AttemptId, faultId);
        }
    }

    private async Task InjectSqlAsync(
        AttemptProvisionInfo info, JsonElement inj, string faultId, bool requiresFile, JsonObject parameters,
        string? packageRoot, SandboxRoleSession session, int timeout, CancellationToken ct)
    {
        var file = Str(inj, "file");
        if (requiresFile && string.IsNullOrWhiteSpace(file))
        {
            throw new InvalidOperationException($"故障 {faultId} 需要注入片段文件（file）");
        }
        if (string.IsNullOrWhiteSpace(file)) return;
        var path = ResolvePackageFile(info, file);
        if (path is null || !File.Exists(path)) throw new InvalidOperationException($"注入文件不存在：{file}");
        var sql = PlaceholderRenderer.Render(await File.ReadAllTextAsync(path, ct), parameters);
        await db.ExecuteAsync(session, sql, TimeSpan.FromSeconds(timeout), ct);
    }

    private async Task InjectContainerAsync(
        AttemptProvisionInfo info, JsonElement inj, string faultId, bool requiresFile, JsonObject parameters,
        string? packageRoot, SandboxRoleSession session, Dictionary<string, string> p, int timeout, CancellationToken ct)
    {
        // 05 §1.2：requiresFile 或声明了 file 的类型，渲染后写入 /workspace/.dtp/inject/{faultId}.sh 并 bash 执行
        var file = Str(inj, "file");
        if (requiresFile && string.IsNullOrWhiteSpace(file))
        {
            throw new InvalidOperationException($"故障 {faultId} 需要注入片段文件（file）");
        }
        if (!string.IsNullOrWhiteSpace(file))
        {
            var path = ResolvePackageFile(info, file);
            if (path is null || !File.Exists(path)) throw new InvalidOperationException($"注入文件不存在：{file}");
            var script = PlaceholderRenderer.Render(await File.ReadAllTextAsync(path, ct), parameters);
            await RunScriptAsync(info, session, faultId, script, [], timeout, ct);
            return;
        }

        switch (faultId)
        {
            case "OPS-DISK-FULL":
            {
                // 写入量同时受容器磁盘配额约束（再额外留 64MB 触发 ENOSPC），避免配额未启用时写满宿主磁盘
                var quotaMb = _sandbox.DiskLimitMiB > 0 ? (_sandbox.DiskLimitMiB + 64).ToString() : "0";
                await RunScriptAsync(info, session, faultId, DiskFullScript,
                    [session.Engine == "mysql" ? MySqlDataDir : PgDataDir, Int(p, "fillPercent", 95).ToString(), quotaMb], timeout, ct);
                return;
            }
            case "OPS-BACKUP-FILE-TRUNCATED":
            {
                var target = Get(p, "targetPath") ?? throw new InvalidOperationException("OPS-BACKUP-FILE-TRUNCATED 缺少 params.targetPath");
                if (!target.StartsWith('/')) throw new InvalidOperationException("OPS-BACKUP-FILE-TRUNCATED 的 targetPath 必须是容器内绝对路径");
                await RunScriptAsync(info, session, faultId, TruncateScript,
                    [target, Int(p, "keepPercent", 50).ToString()], timeout, ct);
                return;
            }
            case "OPS-LOCK-CONTENTION":
                await RunBackgroundAsync(info, session, faultId, session.Engine == "mysql" ? LockContentionMySql : LockContentionPg,
                    [session.RootPassword, Int(p, "holdSeconds", 30).ToString()], timeout, ct);
                return;
            case "OPS-DEADLOCK":
                await RunBackgroundAsync(info, session, faultId, session.Engine == "mysql" ? DeadlockMySql : DeadlockPg,
                    [session.RootPassword, Int(p, "repeatSeconds", 30).ToString()], timeout, ct);
                return;
            case "OPS-CONNECTION-EXHAUSTED":
                await RunBackgroundAsync(info, session, faultId, session.Engine == "mysql" ? ConnectionExhaustedMySql : ConnectionExhaustedPg,
                    [session.RootPassword, Int(p, "connections", 10).ToString(), Int(p, "holdSeconds", 60).ToString()], timeout, ct);
                return;
            case "OPS-SLOW-QUERY":
                await RunBackgroundAsync(info, session, faultId, session.Engine == "mysql" ? SlowQueryMySql : SlowQueryPg,
                    [session.RootPassword, Int(p, "holdSeconds", 60).ToString()], timeout, ct);
                return;
            case "OPS-CONFIG-OVERRIDE":
            {
                var setting = Get(p, "setting") ?? throw new InvalidOperationException("OPS-CONFIG-OVERRIDE 缺少 params.setting");
                var value = Get(p, "value") ?? throw new InvalidOperationException("OPS-CONFIG-OVERRIDE 缺少 params.value");
                if (!SettingPattern().IsMatch(setting) || !SettingPattern().IsMatch(value))
                {
                    throw new InvalidOperationException("OPS-CONFIG-OVERRIDE 的 setting/value 只允许字母、数字与 _ . -");
                }
                var content = session.Engine == "mysql" ? $"[mysqld]\n{setting}={value}\n" : $"{setting} = {value}\n";
                var target = session.Engine == "mysql" ? "/etc/mysql/conf.d/dtp-override.cnf" : $"{PgDataDir}/dtp-override.conf";
                await RunScriptAsync(info, session, faultId, WriteConfigScript, [target, content], timeout, ct);
                await RestartAndWaitAsync(session, ct);
                return;
            }
            case "OPS-BINLOG-DISABLED":
            {
                var target = session.Engine == "mysql" ? "/etc/mysql/conf.d/dtp-binlog.cnf" : $"{PgDataDir}/dtp-override.conf";
                var content = session.Engine == "mysql" ? "[mysqld]\nskip-log-bin\n" : "wal_level = minimal\n";
                await RunScriptAsync(info, session, faultId, WriteConfigScript, [target, content], timeout, ct);
                await RestartAndWaitAsync(session, ct);
                return;
            }
            case "OPS-DATA-DIR-CORRUPT":
            {
                var whichFile = Get(p, "file") ?? throw new InvalidOperationException("OPS-DATA-DIR-CORRUPT 缺少 params.file（ibdata1 / pg_control / redo）");
                var target = whichFile switch
                {
                    "ibdata1" when session.Engine == "postgresql" => throw new InvalidOperationException("ibdata1 仅适用于 MySQL"),
                    "pg_control" or "redo" when session.Engine == "mysql" => throw new InvalidOperationException($"{whichFile} 仅适用于 PostgreSQL"),
                    "ibdata1" => "/var/lib/mysql-data/ibdata1",
                    "pg_control" => "/var/lib/postgresql/data-layer/global/pg_control",
                    "redo" => "/var/lib/postgresql/data-layer/pg_wal",
                    _ => throw new InvalidOperationException($"不支持的数据文件类型：{whichFile}"),
                };
                // 05 §3：在数据库“停止”状态下写入随机字节；这里用 SIGSTOP 暂停进程（容器保持运行），
                // 破坏数据文件后 SIGCONT 恢复，用户排查日志并从备份恢复。
                await RunScriptAsync(info, session, faultId, DataDirCorruptScript, [target], timeout, ct);
                return;
            }
            default:
                if (faultId.StartsWith("MIG-", StringComparison.Ordinal) || faultId.StartsWith("REP-", StringComparison.Ordinal))
                {
                    await InjectMigRepContainerAsync(info, faultId, session, p, timeout, ct);
                    return;
                }
                throw new NotSupportedException($"故障 {faultId} 的 container 注入尚未实现");
        }
    }

    private async Task InjectControlAsync(AttemptProvisionInfo info, string faultId, SandboxRoleSession session, Dictionary<string, string> p, int timeout, CancellationToken ct)
    {
        switch (faultId)
        {
            case "REP-MASTER-CRASH":
            case "REP-REPLICA-CRASH":
            {
                // 容器内 mysqld/postgres 是 PID 1，容器内 kill 对其无效（内核忽略 init 进程信号）；
                // 改用 Docker API 杀/停容器来模拟数据库进程崩溃，用户通过拓扑视图“启动”恢复（触发崩溃恢复/重启复制）。
                var signal = (Get(p, "signal") ?? "KILL").ToUpperInvariant();
                if (signal == "KILL") await docker.KillContainerAsync(session.ContainerId, ct);
                else await docker.StopContainerAsync(session.ContainerId, ct);
                await store.SetContainerStateAsync(info.AttemptId, session.Role, "stopped", removed: false, ct);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Min(timeout, 30));
                while (DateTimeOffset.UtcNow < deadline)
                {
                    if (!await docker.IsRunningAsync(session.ContainerId, ct)) return;
                    await Task.Delay(300, ct);
                }
                throw new InvalidOperationException($"{faultId} 注入后容器仍在运行");
            }
            case "OPS-SERVICE-STOPPED":
            {
                // 05 §3：docker stop 目标容器（signal=KILL 时强杀）
                var signal = (Get(p, "signal") ?? "TERM").ToUpperInvariant();
                if (signal == "KILL") await docker.KillContainerAsync(session.ContainerId, ct);
                else await docker.StopContainerAsync(session.ContainerId, ct);
                await store.SetContainerStateAsync(info.AttemptId, session.Role, "stopped", removed: false, ct);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Min(timeout, 30));
                while (DateTimeOffset.UtcNow < deadline)
                {
                    if (!await docker.IsRunningAsync(session.ContainerId, ct)) return;
                    await Task.Delay(300, ct);
                }
                throw new InvalidOperationException("OPS-SERVICE-STOPPED 注入后容器仍在运行");
            }
            default:
                throw new NotSupportedException($"故障 {faultId} 的 control 注入尚未实现（随 M5 复制拓扑接入）");
        }
    }

    /// <summary>写入 /workspace/.dtp/inject/{faultId}.sh 并在容器内以默认用户 bash 执行，只看退出码。</summary>
    private async Task RunScriptAsync(
        AttemptProvisionInfo info, SandboxRoleSession session, string faultId, string script,
        IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct)
    {
        var hostPath = WriteInjectScript(info, faultId, script);
        var cmd = new List<string> { "bash", "/workspace/.dtp/inject/" + Path.GetFileName(hostPath) };
        cmd.AddRange(args);
        var result = await docker.ExecShellAsync(session.ContainerId, cmd, TimeSpan.FromSeconds(timeoutSeconds), ct);
        if (result.TimedOut || result.ExitCode != 0)
        {
            var tail = result.Output.Length > 500 ? result.Output[^500..] : result.Output;
            throw new InvalidOperationException($"故障 {faultId} 注入失败（exit={result.ExitCode}, timedOut={result.TimedOut}）：{tail}");
        }
    }

    /// <summary>后台持续型注入（05 §6）：nohup 启动同一脚本并立即返回，脚本进程命令行带 faultId 便于排查/清理。</summary>
    private async Task RunBackgroundAsync(
        AttemptProvisionInfo info, SandboxRoleSession session, string faultId, string body,
        IReadOnlyList<string> args, int timeoutSeconds, CancellationToken ct)
    {
        var path = "/workspace/.dtp/inject/" + faultId + ".sh";
        var script = "if [ -z \"${DTP_INJECT_WORKER:-}\" ]; then\n"
            + "  DTP_INJECT_WORKER=1 nohup bash \"" + path + "\" \"$@\" >/dev/null 2>&1 &\n"
            + "  exit 0\n"
            + "fi\n" + body;
        await RunScriptAsync(info, session, faultId, script, args, timeoutSeconds, ct);
    }

    private string WriteInjectScript(AttemptProvisionInfo info, string faultId, string script)
    {
        var injectDir = Path.Combine(SandboxPaths.WorkspaceDir(_sandbox.DataDir, info.AttemptId), ".dtp", "inject");
        Directory.CreateDirectory(injectDir);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(injectDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        var hostPath = Path.Combine(injectDir, faultId + ".sh");
        File.WriteAllText(hostPath, "#!/usr/bin/env bash\nset -euo pipefail\n" + script);
        return hostPath;
    }

    private async Task RestartAndWaitAsync(SandboxRoleSession session, CancellationToken ct)
    {
        await docker.StopContainerAsync(session.ContainerId, ct);
        await docker.StartContainerAsync(session.ContainerId, ct);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(90);
        Exception? last = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                await db.ExecuteAsync(session, "SELECT 1", TimeSpan.FromSeconds(3), ct);
                return;
            }
            catch (SandboxDbException ex)
            {
                last = ex;
                await Task.Delay(1000, ct);
            }
        }
        throw new InvalidOperationException("故障注入重启数据库后 90 秒内未恢复可连接：" + last?.Message);
    }

    private string? ResolvePackageFile(AttemptProvisionInfo info, string file)
    {
        var workspace = SandboxPaths.WorkspaceDir(_sandbox.DataDir, info.AttemptId);
        var root = Path.GetFullPath(Path.Combine(workspace, ".dtp", "pkg"));
        var candidate = Path.GetFullPath(Path.Combine(root, file.Replace('\\', '/')));
        return candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? candidate : null;
    }

    private static Dictionary<string, string> ReadParams(JsonElement inj, JsonObject parameters)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!inj.TryGetProperty("params", out var pe) || pe.ValueKind != JsonValueKind.Object) return result;
        foreach (var prop in pe.EnumerateObject())
        {
            result[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                ? PlaceholderRenderer.Render(prop.Value.GetString()!, parameters)
                : prop.Value.ToString();
        }
        return result;
    }

    // mysql 官方镜像无 pidof/pgrep：通过 /proc/*/comm 定位 mysqld
    private const string MySqlPidLookup = "pid=$(for p in /proc/[0-9]*; do [ \"$(cat \"$p/comm\" 2>/dev/null)\" = mysqld ] && { basename \"$p\"; break; }; done)";

    private static string sendKill(string signal, string engine)
    {
        if (engine == "mysql")
        {
            return signal == "STOP"
                ? MySqlPidLookup + "; [ -n \"$pid\" ] && kill -TERM \"$pid\""
                : MySqlPidLookup + "; [ -n \"$pid\" ] && kill -KILL \"$pid\"";
        }
        return signal == "STOP"
            ? "su postgres -c 'pg_ctl -D /var/lib/postgresql/data-layer stop -m fast' || true"
            : "kill -KILL $(head -1 /var/lib/postgresql/data-layer/postmaster.pid)";
    }

    private static string? Get(Dictionary<string, string> p, string key) => p.TryGetValue(key, out var v) ? v : null;

    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int Int(JsonElement obj, string name, int fallback) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : fallback;

    private static int Int(Dictionary<string, string> p, string name, int fallback) =>
        p.TryGetValue(name, out var v) && int.TryParse(v, out var i) ? i : fallback;

    [GeneratedRegex("^[A-Za-z0-9_.-]+$")]
    private static partial Regex SettingPattern();

    // ---- 内置注入脚本（容器内 bash；参数由位置参数传入，不拼接进脚本文本）----

    private const string DiskFullScript = """
        dir="$1"; pct="$2"; quota_mb="${3:-0}"
        total=$(df -Pk "$dir" | awk 'NR==2{print $2}')
        avail=$(df -Pk "$dir" | awk 'NR==2{print $4}')
        kb=$(( avail * pct / 100 ))
        if [ "$quota_mb" -gt 0 ]; then
          cap=$(( quota_mb * 1024 ))
          [ "$kb" -gt "$cap" ] && kb=$cap
        fi
        [ "$kb" -lt 1024 ] && kb=1024
        # 预计写满后占用约 pct%（avail 取当前剩余空间，写入 avail*pct/100 后剩余 avail*(100-pct)/100）
        dd if=/dev/zero of="$dir/.dtp-diskfill.bin" bs=1k count="$kb" 2>/dev/null || true
        sync
        echo "disk filled to ~${pct}% (requested $kb KB of $total KB)"
        """;

    private const string TruncateScript = """
        f="$1"; keep="$2"
        [ -f "$f" ] || { echo "目标文件不存在: $f" >&2; exit 1; }
        sz=$(stat -c%s "$f")
        truncate -s $(( sz * keep / 100 )) "$f"
        """;

    // 暂停数据库进程→破坏数据文件→恢复进程；mysql/ptid 与 pg postmaster 用信号而非容器停止，便于后续 exec 排查
    private const string DataDirCorruptScript = """
        target="$1"
        if [ -f /var/lib/postgresql/data-layer/postmaster.pid ]; then
          pid=$(head -1 /var/lib/postgresql/data-layer/postmaster.pid)
        else
          for p in /proc/[0-9]*; do
            if [ "$(cat "$p/comm" 2>/dev/null)" = mysqld ]; then pid=$(basename "$p"); break; fi
          done
        fi
        [ -n "$pid" ] || { echo "找不到数据库进程" >&2; exit 1; }
        kill -STOP "$pid" 2>/dev/null || true
        sleep 1
        if [ -d "$target" ]; then
          # redo：直接破坏最早的 WAL 段文件
          seg=$(ls -1 "$target" 2>/dev/null | grep -E '^[0-9]{24}$' | head -1)
          [ -n "$seg" ] || seg=$(ls -1 "$target" 2>/dev/null | head -1)
          [ -n "$seg" ] && dd if=/dev/urandom of="$target/$seg" bs=1k count=4 conv=notrunc 2>/dev/null
        else
          dd if=/dev/urandom of="$target" bs=1k count=4 conv=notrunc 2>/dev/null
        fi
        kill -CONT "$pid" 2>/dev/null || true
        """;

    private const string WriteConfigScript = """
        target="$1"; content="$2"
        mkdir -p "$(dirname "$target")"
        printf '%s' "$content" > "$target"
        """;

    private const string LockContentionMySql = """
        export MYSQL_PWD="$1"; hold="$2"
        t=$(mysql -h127.0.0.1 -uroot -N -e "SELECT table_name FROM information_schema.tables WHERE table_schema='training' AND table_type='BASE TABLE' ORDER BY table_name LIMIT 1")
        [ -n "$t" ] || { echo "没有可加锁的业务表" >&2; exit 1; }
        mysql -h127.0.0.1 -uroot training -e "LOCK TABLES \`$t\` WRITE; DO SLEEP($hold); UNLOCK TABLES;"
        """;

    private const string LockContentionPg = """
        export PGPASSWORD="$1"; hold="$2"
        t=$(psql -h 127.0.0.1 -U postgres -d training -At -c "select tablename from pg_tables where schemaname='public' order by 1 limit 1")
        [ -n "$t" ] || { echo "没有可加锁的业务表" >&2; exit 1; }
        psql -h 127.0.0.1 -U postgres -d training -c "BEGIN; LOCK TABLE \"$t\" IN ACCESS EXCLUSIVE MODE; SELECT pg_sleep($hold); COMMIT;"
        """;

    private const string DeadlockMySql = """
        export MYSQL_PWD="$1"; repeat="$2"
        read -r t1 t2 <<< "$(mysql -h127.0.0.1 -uroot -N -e "SELECT table_name FROM information_schema.tables WHERE table_schema='training' AND table_type='BASE TABLE' ORDER BY table_name LIMIT 2" | tr '\n' ' ')"
        [ -n "$t1" ] && [ -n "$t2" ] || { echo "需要至少两张业务表才能制造死锁" >&2; exit 1; }
        end=$(( $(date +%s) + repeat ))
        while [ "$(date +%s)" -lt "$end" ]; do
          mysql -h127.0.0.1 -uroot training -e "BEGIN; SELECT * FROM \`$t1\` LIMIT 1 FOR UPDATE; DO SLEEP(1); SELECT * FROM \`$t2\` LIMIT 1 FOR UPDATE; COMMIT;" >/dev/null 2>&1 &
          mysql -h127.0.0.1 -uroot training -e "BEGIN; SELECT * FROM \`$t2\` LIMIT 1 FOR UPDATE; DO SLEEP(1); SELECT * FROM \`$t1\` LIMIT 1 FOR UPDATE; COMMIT;" >/dev/null 2>&1 &
          wait
        done
        """;

    private const string DeadlockPg = """
        export PGPASSWORD="$1"; repeat="$2"
        read -r t1 t2 <<< "$(psql -h 127.0.0.1 -U postgres -d training -At -c "select tablename from pg_tables where schemaname='public' order by 1 limit 2" | tr '\n' ' ')"
        [ -n "$t1" ] && [ -n "$t2" ] || { echo "需要至少两张业务表才能制造死锁" >&2; exit 1; }
        end=$(( $(date +%s) + repeat ))
        while [ "$(date +%s)" -lt "$end" ]; do
          psql -h 127.0.0.1 -U postgres -d training -c "BEGIN; SELECT * FROM \"$t1\" LIMIT 1 FOR UPDATE; SELECT pg_sleep(1); SELECT * FROM \"$t2\" LIMIT 1 FOR UPDATE; COMMIT;" >/dev/null 2>&1 &
          psql -h 127.0.0.1 -U postgres -d training -c "BEGIN; SELECT * FROM \"$t2\" LIMIT 1 FOR UPDATE; SELECT pg_sleep(1); SELECT * FROM \"$t1\" LIMIT 1 FOR UPDATE; COMMIT;" >/dev/null 2>&1 &
          wait
        done
        """;

    private const string ConnectionExhaustedMySql = """
        export MYSQL_PWD="$1"; n="$2"; hold="$3"
        for i in $(seq 1 "$n"); do
          mysql -h127.0.0.1 -uroot -e "SELECT SLEEP($hold)" >/dev/null 2>&1 &
        done
        wait
        """;

    private const string ConnectionExhaustedPg = """
        export PGPASSWORD="$1"; n="$2"; hold="$3"
        for i in $(seq 1 "$n"); do
          psql -h 127.0.0.1 -U postgres -d training -c "SELECT pg_sleep($hold)" >/dev/null 2>&1 &
        done
        wait
        """;

    private const string SlowQueryMySql = """
        export MYSQL_PWD="$1"; hold="$2"
        end=$(( $(date +%s) + hold ))
        while [ "$(date +%s)" -lt "$end" ]; do
          mysql -h127.0.0.1 -uroot -N -e "SELECT COUNT(*) FROM information_schema.columns a, information_schema.columns b, information_schema.columns c" >/dev/null 2>&1 || true
        done
        """;

    private const string SlowQueryPg = """
        export PGPASSWORD="$1"; hold="$2"
        end=$(( $(date +%s) + hold ))
        while [ "$(date +%s)" -lt "$end" ]; do
          psql -h 127.0.0.1 -U postgres -d training -At -c "SELECT count(*) FROM generate_series(1,20000) a, generate_series(1,20000) b" >/dev/null 2>&1 || true
        done
        """;
}
