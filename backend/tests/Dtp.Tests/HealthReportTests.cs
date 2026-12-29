using Dtp.Shared;
using Dtp.Shared.Health;

namespace Dtp.Tests;

public class HealthReportTests
{
    [Fact]
    public void Aggregate_is_healthy_when_all_entries_healthy()
    {
        var entries = new[]
        {
            new HealthEntry("self", HealthEntry.Healthy),
            new HealthEntry("postgres", HealthEntry.Healthy, "1"),
        };
        Assert.Equal(HealthEntry.Healthy, HealthReport.AggregateStatus(entries));
    }

    [Theory]
    [InlineData(HealthEntry.Degraded, HealthEntry.Healthy, HealthEntry.Degraded)]
    [InlineData(HealthEntry.Unhealthy, HealthEntry.Degraded, HealthEntry.Unhealthy)]
    [InlineData(HealthEntry.Unhealthy, HealthEntry.Unhealthy, HealthEntry.Unhealthy)]
    public void Aggregate_picks_worst_status(string first, string second, string expected)
    {
        var entries = new[]
        {
            new HealthEntry("a", first),
            new HealthEntry("b", second),
        };
        Assert.Equal(expected, HealthReport.AggregateStatus(entries));
    }

    [Fact]
    public void ToJson_contains_service_status_and_checks()
    {
        var json = HealthReport.ToJson(
            "api",
            new[]
            {
                new HealthEntry("self", HealthEntry.Healthy),
                new HealthEntry("postgres", HealthEntry.Unhealthy, "boom"),
            },
            DateTimeOffset.Parse("2026-12-29T00:00:00Z"));

        Assert.Contains("\"service\":\"api\"", json);
        Assert.Contains("\"status\":\"Unhealthy\"", json);
        Assert.Contains("\"postgres\"", json);
        Assert.Contains("boom", json);
        Assert.Contains("2026-12-29T00:00:00", json);
    }

    [Fact]
    public void AppInfo_has_product_name()
    {
        Assert.Equal("DatabaseTrainingPlatform", AppInfo.ProductName);
    }
}
