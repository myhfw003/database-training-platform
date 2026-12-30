using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Logging;

namespace Dtp.Worker.Executor;

public sealed record SandboxContainerSpec(
    long AttemptId,
    long UserId,
    long TaskId,
    string Role,
    string Image,
    string ContainerName,
    string NetworkName,
    string WorkspaceHostDir,
    IReadOnlyDictionary<string, string> Env,
    long MemoryMiB,
    double CpuCores,
    long PidsLimit,
    IList<string>? Cmd = null,
    long DiskLimitMiB = 0);

public sealed record SandboxContainerHandle(string ContainerId, string ContainerName);

public sealed record ExecShellResult(int ExitCode, string Output, bool TimedOut);

/// <summary>
/// Docker Engine API 封装（仅 Worker 持有 socket，02 §10）。所有对象以 dtp.* 标签归属，清理不依赖内存状态。
/// </summary>
public sealed class DockerSandboxClient : IDisposable
{
    private readonly DockerClient _client;
    private readonly string _selfContainerId;

    public DockerSandboxClient(SandboxOptions options)
    {
        _client = new DockerClientBuilder()
            .WithEndpoint(new Uri("unix://" + options.SocketPath))
            .WithTimeout(TimeSpan.FromSeconds(30))
            .Build();
        // 容器内 hostname 默认是容器 ID 前 12 位；Worker 需加入 attempt 网络直连沙箱数据库（02 §10）
        _selfContainerId = Environment.GetEnvironmentVariable("HOSTNAME") ?? Environment.MachineName;
    }

    public IDockerClient Client => _client;

    public string? SelfContainerId => _selfContainerId;

    public async Task<string?> GetEngineVersionAsync(CancellationToken ct = default)
    {
        var version = await _client.System.GetVersionAsync(ct);
        return version.Version;
    }

    public async Task<bool> ImageExistsAsync(string image, CancellationToken ct = default)
    {
        try
        {
            await _client.Images.InspectImageAsync(image, ct);
            return true;
        }
        catch (DockerImageNotFoundException)
        {
            return false;
        }
        catch (DockerApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public static Dictionary<string, string> Labels(long attemptId, long userId = 0, long taskId = 0, string? role = null)
    {
        var labels = new Dictionary<string, string>
        {
            ["dtp.managed"] = "true",
            ["dtp.attempt_id"] = attemptId.ToString(),
            ["dtp.user_id"] = userId.ToString(),
            ["dtp.task_id"] = taskId.ToString(),
        };
        if (role is not null) labels["dtp.role"] = role;
        return labels;
    }

    public async Task<string> EnsureNetworkAsync(long attemptId, long userId, long taskId, CancellationToken ct = default)
    {
        var name = SandboxPaths.NetworkName(attemptId);
        var labels = Labels(attemptId, userId, taskId);
        try
        {
            var created = await _client.Networks.CreateNetworkAsync(new NetworksCreateParameters
            {
                Name = name,
                Driver = "bridge",
                Labels = labels,
            }, ct);
            return created.ID;
        }
        catch (DockerApiException)
        {
            var existing = await _client.Networks.ListNetworksAsync(new NetworksListParameters
            {
                Filters = new Dictionary<string, IDictionary<string, bool>>
                {
                    ["name"] = new Dictionary<string, bool> { [name] = true },
                },
            }, ct);
            var found = existing.FirstOrDefault(n => n.Name == name);
            if (found is null) throw;
            return found.ID;
        }
    }

    public async Task ConnectSelfToNetworkAsync(string networkId, ILogger logger, CancellationToken ct = default)
    {
        try
        {
            await _client.Networks.ConnectNetworkAsync(networkId, new NetworkConnectParameters
            {
                Container = _selfContainerId,
            }, ct);
        }
        catch (DockerApiException ex)
        {
            // 宿主机直接运行时（非容器内）无法连接自身，Worker 仍可通过 bridge 网关访问容器 IP
            logger.LogDebug(ex, "worker 自身未能加入网络 {NetworkId}（可能非容器内运行）", networkId);
        }
    }

    /// <summary>Worker 容器被 recreate 后需要重新加入已有沙箱网络，否则无法访问旧沙箱数据库。</summary>
    public async Task ConnectSelfToNetworkByNameAsync(string networkName, ILogger logger, CancellationToken ct = default)
    {
        var existing = await _client.Networks.ListNetworksAsync(new NetworksListParameters
        {
            Filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["name"] = new Dictionary<string, bool> { [networkName] = true },
            },
        }, ct);
        var found = existing.FirstOrDefault(n => n.Name == networkName);
        if (found is null)
        {
            logger.LogWarning("sandbox network {Network} not found during recovery", networkName);
            return;
        }
        await ConnectSelfToNetworkAsync(found.ID, logger, ct);
    }

    public async Task DisconnectSelfAsync(string networkId, CancellationToken ct = default)
    {
        try
        {
            await _client.Networks.DisconnectNetworkAsync(networkId, new NetworkDisconnectParameters
            {
                Container = _selfContainerId,
                Force = true,
            }, ct);
        }
        catch (DockerApiException)
        {
            // 已断开或网络已删除
        }
    }

    public async Task<SandboxContainerHandle> CreateAndStartAsync(SandboxContainerSpec spec, CancellationToken ct = default)
    {
        var labels = Labels(spec.AttemptId, spec.UserId, spec.TaskId, spec.Role);
        var parameters = new CreateContainerParameters
        {
            Name = spec.ContainerName,
            Image = spec.Image,
            Cmd = spec.Cmd,
            Env = spec.Env.Select(kv => $"{kv.Key}={kv.Value}").ToList(),
            Labels = labels,
            WorkingDir = "/workspace",
            HostConfig = new HostConfig
            {
                Binds = [$"{spec.WorkspaceHostDir}:/workspace"],
                Memory = spec.MemoryMiB * 1024 * 1024,
                NanoCPUs = (long)(spec.CpuCores * 1_000_000_000d),
                PidsLimit = spec.PidsLimit,
                // XFS + pquota 下的容器可写层上限；未配置 0 则不限制
                StorageOpt = spec.DiskLimitMiB > 0
                    ? new Dictionary<string, string> { ["size"] = $"{spec.DiskLimitMiB}m" }
                    : null,
                // 公测 P1：宿主机整机重启后沙箱容器自动拉起（被主动 stop 的容器不会被 unless-stopped 拉起），Worker 启动后重建会话
                RestartPolicy = new RestartPolicy { Name = RestartPolicyKind.UnlessStopped },
                NetworkMode = spec.NetworkName,
                // 不申请特权能力（02 §10）；禁止容器内进程通过 setuid 提权
                Privileged = false,
                SecurityOpt = ["no-new-privileges:true"],
            },
            NetworkingConfig = new NetworkingConfig
            {
                EndpointsConfig = new Dictionary<string, EndpointSettings>
                {
                    [spec.NetworkName] = new EndpointSettings(),
                },
            },
        };
        var created = await _client.Containers.CreateContainerAsync(parameters, ct);
        await _client.Containers.StartContainerAsync(created.ID, new ContainerStartParameters(), ct);
        return new SandboxContainerHandle(created.ID, spec.ContainerName);
    }

    public async Task<string?> GetContainerIpAsync(string containerId, string networkName, CancellationToken ct = default)
    {
        var inspect = await _client.Containers.InspectContainerAsync(containerId, ct);
        if (inspect.NetworkSettings?.Networks is null) return null;
        if (inspect.NetworkSettings.Networks.TryGetValue(networkName, out var endpoint)) return endpoint.IPAddress;
        return inspect.NetworkSettings.Networks.Values.Select(v => v.IPAddress).FirstOrDefault(ip => !string.IsNullOrEmpty(ip));
    }

    public async Task StopContainerAsync(string containerId, CancellationToken ct = default)
    {
        try
        {
            await _client.Containers.StopContainerAsync(containerId, new ContainerStopParameters { WaitBeforeKillSeconds = 5 }, ct);
        }
        catch (DockerApiException)
        {
            // 已停止
        }
    }

    public async Task StartContainerAsync(string containerId, CancellationToken ct = default)
    {
        await _client.Containers.StartContainerAsync(containerId, new ContainerStartParameters(), ct);
    }

    public async Task KillContainerAsync(string containerId, CancellationToken ct = default)
    {
        try
        {
            await _client.Containers.KillContainerAsync(containerId, new ContainerKillParameters { Signal = "KILL" }, ct);
        }
        catch (DockerApiException)
        {
            // 已停止
        }
    }

    public async Task PauseContainerAsync(string containerId, CancellationToken ct = default)
    {
        await _client.Containers.PauseContainerAsync(containerId, ct);
    }

    public async Task<bool> IsRunningAsync(string containerId, CancellationToken ct = default)
    {
        try
        {
            var inspect = await _client.Containers.InspectContainerAsync(containerId, ct);
            return inspect.State?.Running == true;
        }
        catch (DockerApiException)
        {
            return false;
        }
    }

    public async Task RemoveContainerAsync(string containerIdOrName, CancellationToken ct = default)
    {
        try
        {
            await _client.Containers.RemoveContainerAsync(containerIdOrName, new ContainerRemoveParameters { Force = true, RemoveVolumes = true }, ct);
        }
        catch (DockerApiException)
        {
            // 已不存在
        }
    }

    public async Task<IList<ContainerListResponse>> ListManagedContainersAsync(CancellationToken ct = default)
    {
        return await _client.Containers.ListContainersAsync(new ContainersListParameters
        {
            All = true,
            Filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["label"] = new Dictionary<string, bool> { ["dtp.managed=true"] = true },
            },
        }, ct);
    }

    public async Task RemoveAttemptObjectsAsync(long attemptId, CancellationToken ct = default)
    {
        var filters = new Dictionary<string, IDictionary<string, bool>>
        {
            ["label"] = new Dictionary<string, bool>
            {
                ["dtp.managed=true"] = true,
                [$"dtp.attempt_id={attemptId}"] = true,
            },
        };
        var containers = await _client.Containers.ListContainersAsync(new ContainersListParameters { All = true, Filters = filters }, ct);
        foreach (var c in containers)
        {
            await RemoveContainerAsync(c.ID, ct);
        }

        var networks = await _client.Networks.ListNetworksAsync(new NetworksListParameters { Filters = filters }, ct);
        foreach (var n in networks)
        {
            await DisconnectSelfAsync(n.ID, ct);
            try
            {
                await _client.Networks.DeleteNetworkAsync(n.ID, ct);
            }
            catch (DockerApiException)
            {
                // 仍有端点连接时删除失败，留给 Reaper 下一轮
            }
        }
    }

    public async Task<(string ExecId, MultiplexedStream Stream)> StartShellExecAsync(string containerId, CancellationToken ct = default)
    {
        var created = await _client.Exec.CreateContainerExecAsync(containerId, new ContainerExecCreateParameters
        {
            AttachStdin = true,
            AttachStdout = true,
            AttachStderr = true,
            TTY = true,
            Cmd = ["bash", "-l"],
            WorkingDir = "/workspace",
        }, ct);
        var stream = await _client.Exec.StartContainerExecAsync(created.ID, new ContainerExecStartParameters
        {
            Detach = false,
            TTY = true,
        }, ct);
        return (created.ID, stream);
    }

    public async Task ResizeExecAsync(string execId, uint cols, uint rows, CancellationToken ct = default)
    {
        await _client.Exec.ResizeExecTtyAsync(execId, new ContainerResizeParameters
        {
            Height = rows,
            Width = cols,
        }, ct);
    }

    public async Task<ExecShellResult> ExecShellAsync(string containerId, IList<string> cmd, TimeSpan timeout, CancellationToken ct = default)
    {
        var created = await _client.Exec.CreateContainerExecAsync(containerId, new ContainerExecCreateParameters
        {
            AttachStdin = false,
            AttachStdout = true,
            AttachStderr = true,
            TTY = false,
            Cmd = cmd,
        }, ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        using var stream = await _client.Exec.StartContainerExecAsync(created.ID, new ContainerExecStartParameters
        {
            Detach = false,
            TTY = false,
        }, cts.Token);
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        try
        {
            await stream.CopyOutputToAsync(Stream.Null, stdout, stderr, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return new ExecShellResult(-1, "命令执行超时", true);
        }
        var inspect = await _client.Exec.InspectContainerExecAsync(created.ID, ct);
        var output = System.Text.Encoding.UTF8.GetString(stdout.ToArray()) + System.Text.Encoding.UTF8.GetString(stderr.ToArray());
        return new ExecShellResult(inspect.ExitCode is { } code ? (int)code : -1, output, false);
    }

    public void Dispose() => _client.Dispose();
}
