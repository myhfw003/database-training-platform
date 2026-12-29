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
/// 执行 attempt 作业（02 §3.2、§11.1）：single 拓扑的建网络/起容器/等待就绪/销毁。
/// 其他拓扑在 M5 接入；evaluate 在 M3 接入。
/// </summary>
public sealed class AttemptOrchestrator(
    DockerSandboxClient docker,
    SandboxRegistry registry,
    WorkerStore store,
    InternalEventClient events,
    Evaluator evaluator,
    PackageProvisioner provisioner,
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
            var engine = ReadString(root, "db", "engine")?.ToLowerInvariant();
            var image = ReadString(root, "db", "image");
            if (engine is not ("mysql" or "postgresql") || string.IsNullOrWhiteSpace(image))
            {
                throw new InvalidOperationException("任务包未声明有效的 db.engine / db.image");
            }
            if (info.Topology != "single")
            {
                throw new NotSupportedException($"拓扑 {info.Topology} 在 M2 尚未支持");
            }
            if (!await docker.ImageExistsAsync(image, ct))
            {
                throw new InvalidOperationException($"镜像 {image} 不存在于宿主机，请联系管理员导入镜像");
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
            const string database = "training";
            var env = new Dictionary<string, string>();
            if (engine == "mysql")
            {
                env["MYSQL_ROOT_PASSWORD"] = password;
                env["MYSQL_ROOT_HOST"] = "%";
                env["MYSQL_DATABASE"] = database;
            }
            else
            {
                env["POSTGRES_PASSWORD"] = password;
                env["POSTGRES_DB"] = database;
            }

            const string role = "primary";
            var networkName = SandboxPaths.NetworkName(attemptId);
            var networkId = await docker.EnsureNetworkAsync(attemptId, info.UserId, info.TaskId, ct);
            await docker.ConnectSelfToNetworkAsync(networkId, logger, ct);

            var containerName = SandboxPaths.ContainerName(attemptId, role);
            // 半成品容器（上次重试遗留）先清理
            await docker.RemoveContainerAsync(containerName, ct);
            var handle = await docker.CreateAndStartAsync(new SandboxContainerSpec(
                attemptId, info.UserId, info.TaskId, role, image, containerName, networkName, workspaceDir, env,
                _sandbox.MemoryMiB, _sandbox.CpuCores, _sandbox.PidsLimit), ct);
            await store.UpsertContainerAsync(attemptId, role, containerName, handle.ContainerId, networkName, "created", ct);

            var ip = await WaitForIpAsync(handle.ContainerId, networkName, ct);
            var port = engine == "mysql" ? 3306 : 5432;
            await WaitForDatabaseAsync(engine, ip, port, password, database, ct);
            await store.UpsertContainerAsync(attemptId, role, containerName, handle.ContainerId, networkName, "ready", ct);

            var session = new SandboxRoleSession(
                role, containerName, handle.ContainerId, networkName, ip, engine, port,
                engine == "mysql" ? "root" : "postgres", password, database, image);
            registry.Set(attemptId, new Dictionary<string, SandboxRoleSession> { [role] = session });

            // 04 §6.5：就绪后执行 topologySetup（M5）→ init → seedData，再上报 ready
            await provisioner.RunAsync(info, ct);

            var applied = await events.SendAsync(attemptId, new AttemptEventRequest("ready", "worker", "provisioned"), ct);
            logger.LogInformation("attempt {AttemptId} provisioned ({Engine} {Image}) applied={Applied}", attemptId, engine, image, applied);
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
