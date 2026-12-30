using System.Collections.Concurrent;

namespace Dtp.Worker.Executor;

/// <summary>
/// 沙箱会话表（仅 Worker 内存）：数据库超级用户口令只存在此处与容器启动参数中，不落元数据库（02 §3.3、§10）。
/// Worker 重启后内存会话丢失，终端/SQL 需要重新开始实验。
/// </summary>
public sealed record SandboxRoleSession(
    string Role,
    string ContainerName,
    string ContainerId,
    string NetworkName,
    string IpAddress,
    string Engine,
    int Port,
    string RootUser,
    string RootPassword,
    string Database,
    string Image);

public sealed class SandboxRegistry
{
    private readonly ConcurrentDictionary<long, IReadOnlyDictionary<string, SandboxRoleSession>> _sessions = new();

    public void Set(long attemptId, IReadOnlyDictionary<string, SandboxRoleSession> roles) => _sessions[attemptId] = roles;

    public void Remove(long attemptId) => _sessions.TryRemove(attemptId, out _);

    /// <summary>容器启动/停止后刷新会话 IP（停止的容器 Docker 会返回 "invalid IP" 或空串）。</summary>
    public bool UpdateIpAddress(long attemptId, string role, string ipAddress)
    {
        if (!_sessions.TryGetValue(attemptId, out var roles) || !roles.TryGetValue(role, out var session)) return false;
        var next = new Dictionary<string, SandboxRoleSession>(roles, StringComparer.Ordinal)
        {
            [role] = session with { IpAddress = ipAddress },
        };
        _sessions[attemptId] = next;
        return true;
    }

    public bool TryGetRole(long attemptId, string role, out SandboxRoleSession session)
    {
        if (_sessions.TryGetValue(attemptId, out var roles) && roles.TryGetValue(role, out var found))
        {
            session = found;
            return true;
        }
        session = default!;
        return false;
    }

    public IReadOnlyDictionary<string, SandboxRoleSession>? Get(long attemptId) =>
        _sessions.TryGetValue(attemptId, out var roles) ? roles : null;
}
