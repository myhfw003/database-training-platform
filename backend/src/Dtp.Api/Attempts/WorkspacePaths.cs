namespace Dtp.Api.Attempts;

/// <summary>宿主目录 /data/dtp/attempts/{attemptId}/workspace（02 §4.1）。</summary>
public static class WorkspacePaths
{
    public static string DataDir(IConfiguration config) => config["Storage:DataDir"] ?? "/data/dtp";

    public static string WorkspaceOf(IConfiguration config, long attemptId) =>
        Path.Combine(DataDir(config), "attempts", attemptId.ToString(), "workspace");

    public static bool TryResolveInsideWorkspace(IConfiguration config, long attemptId, string relativePath, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath) || relativePath.Contains('\0'))
        {
            return false;
        }
        var root = Path.GetFullPath(WorkspaceOf(config, attemptId));
        var candidate = Path.GetFullPath(Path.Combine(root, relativePath.Replace('\\', '/')));
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(rootWithSep, StringComparison.Ordinal))
        {
            return false;
        }
        // 内部目录 .dtp 不允许经文件面板访问
        var rel = Path.GetRelativePath(root, candidate).Replace('\\', '/');
        if (rel == ".dtp" || rel.StartsWith(".dtp/", StringComparison.Ordinal))
        {
            return false;
        }
        fullPath = candidate;
        return true;
    }
}
