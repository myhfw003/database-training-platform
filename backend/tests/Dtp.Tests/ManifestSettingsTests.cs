using System.Text.Json;
using Dtp.Api.Attempts;

namespace Dtp.Tests;

public class ManifestSettingsTests
{
    [Theory]
    [InlineData("""{"limits":{"timeoutSeconds":1800}}""", 30, 1800)]
    [InlineData("""{"limits":{}}""", 30, 1800)]
    [InlineData("""{}""", 45, 2700)]
    [InlineData("""{"limits":{"timeoutSeconds":10}}""", 30, 60)]      // 下限 60 秒
    [InlineData("""{"limits":{"timeoutSeconds":999999}}""", 30, 86400)] // 上限 24 小时
    public void Timeout_seconds_prefers_limits_then_estimated_minutes(string manifest, int estimatedMinutes, int expected)
    {
        using var doc = JsonDocument.Parse(manifest);
        Assert.Equal(expected, ManifestSettings.TimeoutSeconds(doc.RootElement, estimatedMinutes));
    }

    [Theory]
    [InlineData("""{"limits":{"hintPenalty":0.25}}""", 0.25)]
    [InlineData("""{}""", 0.5)]
    [InlineData("""{"limits":{"hintPenalty":2}}""", 1.0)]
    [InlineData("""{"limits":{"hintPenalty":-1}}""", 0.0)]
    public void Hint_penalty_defaults_to_half_and_is_clamped(string manifest, double expected)
    {
        using var doc = JsonDocument.Parse(manifest);
        Assert.Equal((decimal)expected, ManifestSettings.HintPenalty(doc.RootElement));
    }

    [Fact]
    public void Reads_db_engine_and_image()
    {
        using var doc = JsonDocument.Parse("""{"db":{"engine":"mysql","image":"mysql:8.4"}}""");
        Assert.Equal("mysql", ManifestSettings.DbEngine(doc.RootElement));
        Assert.Equal("mysql:8.4", ManifestSettings.DbImage(doc.RootElement));
    }

    [Theory]
    [InlineData("single", new[] { "primary" })]
    [InlineData("mysql-replication", new[] { "master", "replica" })]
    [InlineData("pg-replication", new[] { "primary", "standby" })]
    [InlineData("migration", new[] { "source", "target" })]
    public void Roles_match_topology(string topology, string[] expected)
    {
        Assert.Equal(expected, ManifestSettings.RolesFor(topology));
    }

    [Fact]
    public void Only_single_topology_is_enabled_in_m2()
    {
        Assert.True(ManifestSettings.IsSupportedTopology("single"));
        Assert.False(ManifestSettings.IsSupportedTopology("migration"));
        Assert.False(ManifestSettings.IsSupportedTopology("mysql-replication"));
        Assert.False(ManifestSettings.IsSupportedTopology("pg-replication"));
        Assert.True(ManifestSettings.IsKnownTopology("pg-replication"));
        Assert.False(ManifestSettings.IsKnownTopology("unknown"));
    }
}
