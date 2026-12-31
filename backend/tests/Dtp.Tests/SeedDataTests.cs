using System.Text.RegularExpressions;
using Dtp.Api.Auth;
using Dtp.Api.Data;

namespace Dtp.Tests;

public class SeedDataTests
{
    [Fact]
    public void Seven_scenarios_in_documented_order()
    {
        Assert.Equal(7, SeedData.Scenarios.Length);
        Assert.Equal(AuthRules.KnownScenarioSlugs, SeedData.Scenarios.Select(s => s.Slug));
        Assert.Equal(Enumerable.Range(1, 7), SeedData.Scenarios.Select(s => s.Seq));
        Assert.Equal(7, SeedData.Scenarios.Select(s => s.Slug).Distinct().Count());
    }

    [Fact]
    public void Thirty_nine_builtin_placeholder_tasks_with_unique_slugs_and_valid_scenarios()
    {
        Assert.Equal(39, SeedData.Tasks.Length);
        Assert.Equal(39, SeedData.Tasks.Select(t => t.Slug).Distinct().Count());
        var scenarioSlugs = SeedData.Scenarios.Select(s => s.Slug).ToHashSet();
        var all = SeedData.Tasks.All(t =>
            Regex.IsMatch(t.Slug, "^[a-z][a-z0-9-]{2,48}$")
            && scenarioSlugs.Contains(t.ScenarioSlug)
            && t.Difficulty is >= 1 and <= 5
            && t.EstimatedMinutes is >= 1 and <= 240
            && t.DbEngine is "mysql" or "postgresql" or "both"
            && t.Topology is "single" or "mysql-replication" or "pg-replication" or "migration");
        Assert.True(all);
    }

    [Fact]
    public void Cases_only_reference_seeded_tasks_and_faults()
    {
        Assert.Equal(6, SeedData.Cases.Length);
        Assert.Equal(6, SeedData.Cases.Select(c => c.Slug).Distinct().Count());
        var taskSlugs = SeedData.Tasks.Select(t => t.Slug).ToHashSet();
        var faultIds = SeedData.Faults.Select(f => f.FaultId).ToHashSet();
        Assert.All(SeedData.Cases, c =>
        {
            Assert.Contains(c.TaskSlug, taskSlugs);
            Assert.Contains(c.FaultId, faultIds);
        });
    }

    [Fact]
    public void Fault_categories_and_executors_are_in_allowed_sets()
    {
        Assert.All(SeedData.Faults, f =>
        {
            Assert.Contains(f.Category, new[] { "BIZ", "OPS", "MIG", "REP" });
            Assert.Contains(f.Executor, new[] { "sql", "container", "control", "replication" });
        });
    }
}
