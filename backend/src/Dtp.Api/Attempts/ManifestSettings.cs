using System.Text.Json;
using Dtp.Api.Data.Entities;

namespace Dtp.Api.Attempts;

/// <summary>从 task_versions.manifest 读取运行期需要的声明值（04 §4、§4.2）。</summary>
public static class ManifestSettings
{
    public static int TimeoutSeconds(JsonElement manifest, int estimatedMinutes)
    {
        if (manifest.ValueKind == JsonValueKind.Object
            && manifest.TryGetProperty("limits", out var limits)
            && limits.ValueKind == JsonValueKind.Object
            && limits.TryGetProperty("timeoutSeconds", out var t)
            && t.ValueKind == JsonValueKind.Number)
        {
            return Math.Clamp(t.GetInt32(), 60, 24 * 3600);
        }
        return estimatedMinutes * 60;
    }

    public static decimal HintPenalty(JsonElement manifest)
    {
        if (manifest.ValueKind == JsonValueKind.Object
            && manifest.TryGetProperty("limits", out var limits)
            && limits.ValueKind == JsonValueKind.Object
            && limits.TryGetProperty("hintPenalty", out var p)
            && p.ValueKind == JsonValueKind.Number)
        {
            return Math.Clamp(p.GetDecimal(), 0m, 1m);
        }
        return 0.5m;
    }

    public static string? DbImage(JsonElement manifest)
    {
        if (manifest.ValueKind == JsonValueKind.Object
            && manifest.TryGetProperty("db", out var db)
            && db.ValueKind == JsonValueKind.Object
            && db.TryGetProperty("image", out var image)
            && image.ValueKind == JsonValueKind.String)
        {
            return image.GetString();
        }
        return null;
    }

    public static string? DbEngine(JsonElement manifest)
    {
        if (manifest.ValueKind == JsonValueKind.Object
            && manifest.TryGetProperty("db", out var db)
            && db.ValueKind == JsonValueKind.Object
            && db.TryGetProperty("engine", out var engine)
            && engine.ValueKind == JsonValueKind.String)
        {
            return engine.GetString();
        }
        return null;
    }

    /// <summary>拓扑角色（02 §4.2）。</summary>
    public static string[] RolesFor(string topology) => topology switch
    {
        "single" => ["primary"],
        "mysql-replication" => ["master", "replica"],
        "pg-replication" => ["primary", "standby"],
        "migration" => ["source", "target"],
        _ => [],
    };

    /// <summary>M2 只支持 single；其余拓扑在 M5 接入。</summary>
    public static bool IsSupportedTopology(string topology) => topology == "single";

    public static bool IsKnownTopology(string topology) => RolesFor(topology).Length > 0;

    public static int DefaultIdleTimeoutSeconds(TaskVersion version) =>
        TimeoutSeconds(version.Manifest.RootElement, version.EstimatedMinutes);
}
