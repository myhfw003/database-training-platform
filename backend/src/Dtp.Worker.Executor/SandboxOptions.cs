namespace Dtp.Worker.Executor;

/// <summary>Worker 沙箱相关配置（02 §4.4、07 §1.1）。</summary>
public sealed class SandboxOptions
{
    public string DataDir { get; set; } = "/data/dtp";
    public string SocketPath { get; set; } = "/var/run/docker.sock";
    /// <summary>每 Worker 同时 Provisioning 上限（02 §4.4 默认 5）。</summary>
    public int ProvisionConcurrency { get; set; } = 5;
    public long MemoryMiB { get; set; } = 768;
    public double CpuCores { get; set; } = 1.0;
    public long PidsLimit { get; set; } = 256;
    /// <summary>容器可写层磁盘上限（MiB，XFS project quota：--storage-opt size=）；0 表示不限制（仅非 XFS 环境调试用）。</summary>
    public long DiskLimitMiB { get; set; } = 512;
    public int ReadyProbeTimeoutSeconds { get; set; } = 90;
}

public sealed class OrchestrationOptions
{
    public string WorkerId { get; set; } = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
    public int PollIntervalMs { get; set; } = 500;
    public int LeaseSeconds { get; set; } = 30;
    public int HeartbeatSeconds { get; set; } = 10;
    public int OtherConcurrency { get; set; } = 4;
    public string ApiBaseUrl { get; set; } = "http://api:8080";
    public int ReadyLeaseMinutes { get; set; } = 180;
    public int GraceMinutes { get; set; } = 10;
}

public static class SandboxPaths
{
    public static string AttemptDir(string dataDir, long attemptId) =>
        Path.Combine(dataDir, "attempts", attemptId.ToString());

    public static string WorkspaceDir(string dataDir, long attemptId) =>
        Path.Combine(AttemptDir(dataDir, attemptId), "workspace");

    public static string ContainerName(long attemptId, string role) => $"dtp-a{attemptId}-{role}";

    public static string NetworkName(long attemptId) => $"dtp-net-a{attemptId}";
}
