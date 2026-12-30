using System.Security.Cryptography;
using System.Text.Json;
using Dtp.Shared.Internal;
using Dtp.Worker.Orchestration.Evaluation;
using Dtp.Worker.Executor;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Npgsql;

namespace Dtp.Worker.Orchestration;

/// <summary>
/// 执行 attempt 作业（02 §3.2、§11.1）：按拓扑模板建网络/起容器/等待就绪/销毁/重建从库。
/// 支持 single、mysql-replication、pg-replication、migration；evaluate 在 M3 接入。
/// </summary>
public sealed class AttemptOrchestrator(
    DockerSandboxClient docker,
    SandboxRegistry registry,
    WorkerStore store,
    InternalEventClient events,
    Evaluator evaluator,
    PackageProvisioner provisioner,
    InternalKeys internalKeys,
    IOptions<SandboxOptions> sandboxOptions,
    ILogger<AttemptOrchestrator> logger)
{
    private readonly SandboxOptions _sandbox = sandboxOptions.Value;

    public async Task HandleAsync(JobLease lease, CancellationToken ct)
    {
        switch (lease.JobType)
        {
            case JobTypes.Provision:
                await HandleProvisionAsync(lease.AttemptId, ct);
                break;
            case JobTypes.Destroy:
                await HandleDestroyAsync(lease.AttemptId, ct);
                break;
            case JobTypes.RebuildReplica:
                await HandleRebuildReplicaAsync(lease.AttemptId, ct);
                break;
            case JobTypes.Evaluate:
                var trigger = EvaluateQueuePayloadTrigger(lease.Payload);
                await evaluator.EvaluateAsync(lease.AttemptId, trigger, ct);
                break;
            default:
                logger.LogWarning("unsupported job type {JobType} for attempt {AttemptId}", lease.JobType, lease.AttemptId);
                break;
        }
    }

    private async Task HandleProvisionAsync(long attemptId, CancellationToken ct)
    {
        var info = await store.GetProvisionInfoAsync(attemptId, ct);
        if (info is null)
        {
            logger.LogWarning("attempt {AttemptId} not found for provision job", attemptId);
            return;
        }

        if (!await store.TryMarkProvisioningAsync(attemptId, ct))
        {
            logger.LogInformation("attempt {AttemptId} in status {Status}, provision skipped", attemptId, info.Status);
            return;
        }

        try
        {
            using var manifest = JsonDocument.Parse(info.ManifestJson);
            var root = manifest.RootElement;
            var topology = ReadTopLevelString(root, "topology") ?? info.Topology;
            var roleSpecs = BuildRoleSpecs(root, topology);
            foreach (var spec in roleSpecs)
            {
                if (!await docker.ImageExistsAsync(spec.Image, ct))
                {
                    throw new InvalidOperationException($"镜像 {spec.Image} 不存在于宿主机，请联系管理员导入镜像");
                }
            }

            var workspaceDir = SandboxPaths.WorkspaceDir(_sandbox.DataDir, attemptId);
            Directory.CreateDirectory(workspaceDir);
            if (!OperatingSystem.IsWindows())
            {
                // 数据库容器以非 root 用户写 /workspace，需放开目录权限
                File.SetUnixFileMode(workspaceDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);
            }

            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            // 公测 P1：口令明文只留在 Worker 内存与容器启动参数；密文写入 attempt_containers 供 Worker 重启后恢复会话
            var passwordCipher = SandboxCredentialCipher.Encrypt(password, internalKeys.HmacKey);
            const string database = "training";
            var multi = topology != "single";
            var memoryMiB = ReadInt(root, "limits", "memoryMiB") ?? (multi ? Math.Min(512, _sandbox.MemoryMiB) : _sandbox.MemoryMiB);
            var cpuCores = ReadDouble(root, "limits", "cpuCores") ?? (multi ? Math.Min(0.5, _sandbox.CpuCores) : _sandbox.CpuCores);

            var networkName = SandboxPaths.NetworkName(attemptId);
            var networkId = await docker.EnsureNetworkAsync(attemptId, info.UserId, info.TaskId, ct);
            await docker.ConnectSelfToNetworkAsync(networkId, logger, ct);

            var handles = new Dictionary<string, (SandboxContainerHandle Handle, string Ip)>(StringComparer.Ordinal);
            foreach (var spec in roleSpecs)
            {
                var env = new Dictionary<string, string>();
                if (spec.Engine == "mysql")
                {
                    env["MYSQL_ROOT_PASSWORD"] = password;
                    env["MYSQL_ROOT_HOST"] = "%";
                    env["MYSQL_DATABASE"] = database;
                }
                else
                {
                    env["POSTGRES_PASSWORD"] = password;
                    env["POSTGRES_DB"] = database;
                    env["POSTGRES_HOST_AUTH_METHOD"] = "scram-sha-256";
                    // 公测 P0：数据目录放到容器可写层（受 --storage-opt size 配额约束），规避镜像 VOLUME 挂匿名卷绕过配额
                    env["PGDATA"] = "/var/lib/postgresql/data-layer";
                }

                var containerName = SandboxPaths.ContainerName(attemptId, spec.Role);
                // 半成品容器（上次重试遗留）先清理
                await docker.RemoveContainerAsync(containerName, ct);
                // PG 从库先以休眠进程占位，由 pg-reset-standby 脚本 pg_basebackup 后再启动数据库
                var standby = topology == "pg-replication" && spec.Role == "standby";
                IList<string>? cmd = null;
                if (standby)
                {
                    cmd = ["bash", "-c", "trap 'exit 0' TERM INT; while :; do sleep 3600 & wait $!; done"];
                }
                else if (spec.Engine == "mysql")
                {
                    // 公测 P0：数据目录移入容器可写层（受 --storage-opt size 配额约束），规避镜像 VOLUME 挂匿名卷绕过配额
                    // 禁用 native AIO：宿主机 fs.aio-max-nr 默认 65536，约 20 个 mysqld 实例即耗尽，并发扩容时报 io_setup() EAGAIN 启动失败
                    cmd = topology == "mysql-replication"
                        // MySQL 默认 server_id=1，主从必须不同，否则 IO 线程直接报 equal server ids
                        ? [spec.Role == "master" ? "--server-id=1" : "--server-id=2", "--datadir=/var/lib/mysql-data", "--innodb-use-native-aio=0"]
                        : ["--datadir=/var/lib/mysql-data", "--innodb-use-native-aio=0"];
                }
                var handle = await docker.CreateAndStartAsync(new SandboxContainerSpec(
                    attemptId, info.UserId, info.TaskId, spec.Role, spec.Image, containerName, networkName, workspaceDir, env,
                    memoryMiB, cpuCores, _sandbox.PidsLimit, cmd, _sandbox.DiskLimitMiB), ct);
                await store.UpsertContainerAsync(attemptId, spec.Role, containerName, handle.ContainerId, networkName, "created", null, null, null, ct);
                var ip = await WaitForIpAsync(handle.ContainerId, networkName, ct);
                handles[spec.Role] = (handle, ip);
            }

            var sessions = new Dictionary<string, SandboxRoleSession>(StringComparer.Ordinal);
            foreach (var spec in roleSpecs)
            {
                var (handle, ip) = handles[spec.Role];
                var port = spec.Engine == "mysql" ? 3306 : 5432;
                if (!(topology == "pg-replication" && spec.Role == "standby"))
                {
                    await WaitForDatabaseAsync(spec.Engine, ip, port, password, database, ct);
                }
                await store.UpsertContainerAsync(attemptId, spec.Role, handle.ContainerName, handle.ContainerId, networkName, "ready", spec.Engine, port, passwordCipher, ct);
                sessions[spec.Role] = new SandboxRoleSession(
                    spec.Role, handle.ContainerName, handle.ContainerId, networkName, ip, spec.Engine, port,
                    spec.Engine == "mysql" ? "root" : "postgres", password, database, spec.Image);
            }
            registry.Set(attemptId, sessions);

            // 04 §6.5：就绪后执行 topologySetup → init → seedData → injections，再上报 ready
            await provisioner.RunAsync(info, ct);

            var applied = await events.SendAsync(attemptId, new AttemptEventRequest("ready", "worker", "provisioned"), ct);
            logger.LogInformation("attempt {AttemptId} provisioned (topology={Topology}, roles={Roles}) applied={Applied}", attemptId, topology, string.Join(",", roleSpecs.Select(r => $"{r.Role}:{r.Engine}:{r.Image}")), applied);
            if (!applied)
            {
                // 尝试在准备期间已被结束或失败（正常流程不会发生），清理
                await CleanupAsync(attemptId, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "provision failed for attempt {AttemptId}", attemptId);
            await CleanupAsync(attemptId, CancellationToken.None);
            try
            {
                var message = ex.GetBaseException().Message;
                if (message.Length > 500) message = message[..500];
                await events.SendAsync(attemptId, new AttemptEventRequest("failed", "worker", "provision_failed",
                    JsonSerializer.SerializeToElement(new { message })), CancellationToken.None);
            }
            catch (Exception notifyEx)
            {
                logger.LogWarning(notifyEx, "failed to report provision failure for attempt {AttemptId}", attemptId);
                throw;
            }
            throw;
        }
    }

    /// <summary>02 §11.6：从库重建作业（先停复制/清数据，再从主库基础备份并重新配置复制）。</summary>
    private async Task HandleRebuildReplicaAsync(long attemptId, CancellationToken ct)
    {
        var info = await store.GetProvisionInfoAsync(attemptId, ct);
        if (info is null)
        {
            logger.LogWarning("attempt {AttemptId} not found for rebuild_replica job", attemptId);
            return;
        }
        var sessions = registry.Get(attemptId)
                       ?? throw new InvalidOperationException("沙箱会话不存在（Worker 可能已重启），无法重建从库");
        var (replicaRole, primaryRole, builtin) = info.Topology switch
        {
            "mysql-replication" => ("replica", "master", "mysql-rebuild-replica"),
            "pg-replication" => ("standby", "primary", "pg-reset-standby"),
            _ => throw new NotSupportedException($"拓扑 {info.Topology} 不支持重建从库"),
        };
        if (!sessions.TryGetValue(replicaRole, out var replica) || !sessions.TryGetValue(primaryRole, out var primary))
        {
            throw new InvalidOperationException($"拓扑角色会话缺失：{replicaRole}/{primaryRole}");
        }
        var script = TopologyScripts.Get(builtin)!;
        var args = info.Topology == "mysql-replication"
            ? new[] { primary.IpAddress, primary.RootPassword }
            : new[] { primary.IpAddress, primary.RootPassword, primary.Port.ToString() };
        logger.LogInformation("attempt {AttemptId} rebuilding replica via {Builtin}", attemptId, builtin);
        await TopologyScripts.RunAsync(docker, _sandbox, attemptId, replica, builtin, script, args, 300, ct);
        logger.LogInformation("attempt {AttemptId} replica rebuilt", attemptId);
    }

    private async Task HandleDestroyAsync(long attemptId, CancellationToken ct)
    {
        registry.Remove(attemptId);
        await docker.RemoveAttemptObjectsAsync(attemptId, ct);
        await store.MarkContainersRemovedAsync(attemptId, ct);
        logger.LogInformation("attempt {AttemptId} sandbox destroyed", attemptId);
    }

    private async Task CleanupAsync(long attemptId, CancellationToken ct)
    {
        registry.Remove(attemptId);
        try
        {
            await docker.RemoveAttemptObjectsAsync(attemptId, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "cleanup failed for attempt {AttemptId}", attemptId);
        }
        try
        {
            await store.MarkContainersRemovedAsync(attemptId, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "cleanup mark containers failed for attempt {AttemptId}", attemptId);
        }
    }

    private async Task<string> WaitForIpAsync(string containerId, string networkName, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var ip = await docker.GetContainerIpAsync(containerId, networkName, ct);
            if (!string.IsNullOrWhiteSpace(ip)) return ip;
            await Task.Delay(300, ct);
        }
        throw new InvalidOperationException("容器未获得网络地址");
    }

    private async Task WaitForDatabaseAsync(string engine, string ip, int port, string password, string database, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(_sandbox.ReadyProbeTimeoutSeconds);
        Exception? last = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (engine == "mysql")
                {
                    var csb = new MySqlConnectionStringBuilder
                    {
                        Server = ip,
                        Port = (uint)port,
                        UserID = "root",
                        Password = password,
                        Database = database,
                        ConnectionTimeout = 3,
                        Pooling = false,
                    };
                    await using var conn = new MySqlConnection(csb.ConnectionString);
                    await conn.OpenAsync(ct);
                    await using var cmd = new MySqlCommand("SELECT 1", conn);
                    await cmd.ExecuteScalarAsync(ct);
                }
                else
                {
                    var csb = new NpgsqlConnectionStringBuilder
                    {
                        Host = ip,
                        Port = port,
                        Username = "postgres",
                        Password = password,
                        Database = database,
                        Timeout = 3,
                        Pooling = false,
                    };
                    await using var conn = new NpgsqlConnection(csb.ConnectionString);
                    await conn.OpenAsync(ct);
                    await using var cmd = new NpgsqlCommand("SELECT 1", conn);
                    await cmd.ExecuteScalarAsync(ct);
                }
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                await Task.Delay(1000, ct);
            }
        }
        throw new TimeoutException($"数据库在 {_sandbox.ReadyProbeTimeoutSeconds} 秒内未就绪：{last?.GetBaseException().Message}");
    }

    private static string EvaluateQueuePayloadTrigger(JsonDocument payload)
    {
        if (payload.RootElement.ValueKind == JsonValueKind.Object
            && payload.RootElement.TryGetProperty("trigger", out var t)
            && t.ValueKind == JsonValueKind.String)
        {
            var value = t.GetString();
            if (value is "initial" or "operation" or "periodic" or "manual") return value;
        }
        return "operation";
    }

    private sealed record RoleSpec(string Role, string Engine, string Image);

    private static List<RoleSpec> BuildRoleSpecs(JsonElement root, string topology)
    {
        var engine = ReadString(root, "db", "engine")?.ToLowerInvariant();
        var image = ReadString(root, "db", "image");
        var list = new List<RoleSpec>();
        switch (topology)
        {
            case "single":
                if (engine is not ("mysql" or "postgresql") || string.IsNullOrWhiteSpace(image))
                    throw new InvalidOperationException("任务包未声明有效的 db.engine / db.image");
                list.Add(new RoleSpec("primary", engine, image));
                break;
            case "mysql-replication":
                if (engine != "mysql" || string.IsNullOrWhiteSpace(image))
                    throw new InvalidOperationException("mysql-replication 拓扑需要 db.engine=mysql 与 db.image");
                list.Add(new RoleSpec("master", "mysql", image));
                list.Add(new RoleSpec("replica", "mysql", image));
                break;
            case "pg-replication":
                if (engine != "postgresql" || string.IsNullOrWhiteSpace(image))
                    throw new InvalidOperationException("pg-replication 拓扑需要 db.engine=postgresql 与 db.image");
                list.Add(new RoleSpec("primary", "postgresql", image));
                list.Add(new RoleSpec("standby", "postgresql", image));
                break;
            case "migration":
                foreach (var role in new[] { "source", "target" })
                {
                    var e = ReadRoleString(root, role, "engine")?.ToLowerInvariant();
                    var i = ReadRoleString(root, role, "image");
                    if (e is not ("mysql" or "postgresql") || string.IsNullOrWhiteSpace(i))
                        throw new InvalidOperationException($"migration 拓扑缺少 roles.{role}.engine / image");
                    list.Add(new RoleSpec(role, e, i));
                }
                break;
            default:
                throw new NotSupportedException($"拓扑 {topology} 不支持");
        }
        return list;
    }

    private static string? ReadTopLevelString(JsonElement root, string prop) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;

    private static string? ReadRoleString(JsonElement root, string role, string prop)
    {
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Object
            && roles.TryGetProperty(role, out var r) && r.ValueKind == JsonValueKind.Object
            && r.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String)
        {
            return p.GetString();
        }
        return null;
    }

    private static int? ReadInt(JsonElement root, string obj, string prop)
    {
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(obj, out var o) && o.ValueKind == JsonValueKind.Object
            && o.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v))
        {
            return v;
        }
        return null;
    }

    private static double? ReadDouble(JsonElement root, string obj, string prop)
    {
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(obj, out var o) && o.ValueKind == JsonValueKind.Object
            && o.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var v))
        {
            return v;
        }
        return null;
    }

    private static string? ReadString(JsonElement root, string obj, string prop)
    {
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(obj, out var o) && o.ValueKind == JsonValueKind.Object
            && o.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String)
        {
            return p.GetString();
        }
        return null;
    }
}
