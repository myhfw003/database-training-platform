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
    public void All_known_topologies_are_supported_from_m5()
    {
        Assert.True(ManifestSettings.IsSupportedTopology("single"));
        Assert.True(ManifestSettings.IsSupportedTopology("migration"));
        Assert.True(ManifestSettings.IsSupportedTopology("mysql-replication"));
        Assert.True(ManifestSettings.IsSupportedTopology("pg-replication"));
        Assert.False(ManifestSettings.IsSupportedTopology("unknown"));
        Assert.False(ManifestSettings.IsKnownTopology("unknown"));
    }

    [Fact]
    public void Role_specs_resolve_images_from_db_or_roles_map()
    {
        using var single = JsonDocument.Parse("""{"db":{"engine":"mysql","image":"mysql:8.4"}}""");
        Assert.Equal([("primary", "mysql", "mysql:8.4")], ManifestSettings.RoleSpecs(single.RootElement, "single"));

        using var pgRep = JsonDocument.Parse("""{"db":{"engine":"postgresql","image":"postgres:18"}}""");
        Assert.Equal([("primary", "postgresql", "postgres:18"), ("standby", "postgresql", "postgres:18")],
            ManifestSettings.RoleSpecs(pgRep.RootElement, "pg-replication"));

        using var mig = JsonDocument.Parse("""{"db":{"engine":"both"},"roles":{"source":{"engine":"mysql","image":"mysql:8.4"},"target":{"engine":"postgresql","image":"postgres:18"}}}""");
        Assert.Equal([("source", "mysql", "mysql:8.4"), ("target", "postgresql", "postgres:18")],
            ManifestSettings.RoleSpecs(mig.RootElement, "migration"));
    }
}
