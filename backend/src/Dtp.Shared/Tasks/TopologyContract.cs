namespace Dtp.Shared.Tasks;

/// <summary>04 §6.3 平台内置拓扑脚本名（任务包通过 builtin:&lt;name&gt; 引用）。</summary>
public static class TopologyContract
{
    public static readonly IReadOnlySet<string> BuiltinScripts = new HashSet<string>(StringComparer.Ordinal)
    {
        "mysql-setup-replication",
        "mysql-rebuild-replica",
        "pg-setup-replication",
        "pg-reset-standby",
    };
}
