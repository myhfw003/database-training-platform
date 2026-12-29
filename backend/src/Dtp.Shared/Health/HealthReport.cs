using System.Text.Json;

namespace Dtp.Shared.Health;

/// <summary>单个依赖的探测结果。</summary>
public sealed record HealthEntry(string Name, string Status, string? Detail = null)
{
    public const string Healthy = "Healthy";
    public const string Degraded = "Degraded";
    public const string Unhealthy = "Unhealthy";
}

/// <summary>健康检查响应体的统一构造（02 §6、07 §6）。</summary>
public static class HealthReport
{
    public static string AggregateStatus(IEnumerable<HealthEntry> entries)
    {
        var list = entries.ToList();
        if (list.Any(e => e.Status == HealthEntry.Unhealthy)) return HealthEntry.Unhealthy;
        if (list.Any(e => e.Status == HealthEntry.Degraded)) return HealthEntry.Degraded;
        return HealthEntry.Healthy;
    }

    public static string ToJson(string service, IEnumerable<HealthEntry> entries, DateTimeOffset now)
    {
        var list = entries.ToList();
        var payload = new
        {
            service,
            status = AggregateStatus(list),
            timestamp = now.UtcDateTime.ToString("O"),
            checks = list.ToDictionary(
                e => e.Name,
                e => new { status = e.Status, detail = e.Detail }),
        };
        return JsonSerializer.Serialize(payload);
    }
}
