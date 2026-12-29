using Dtp.Api.Catalog;

namespace Dtp.Tests;

public class CatalogRulesTests
{
    private sealed record S(string Slug);

    private static readonly S[] Seven =
    [
        new("design"), new("seed"), new("backup"), new("migrate"),
        new("perf"), new("security"), new("replication"),
    ];

    [Fact]
    public void No_interests_keeps_original_order()
    {
        var ordered = CatalogRules.OrderByInterests(Seven, s => s.Slug, []);
        Assert.Equal(Seven.Select(s => s.Slug), ordered.Select(s => s.Slug));
    }

    [Fact]
    public void Interested_scenarios_come_first_in_interest_order_then_rest()
    {
        var ordered = CatalogRules.OrderByInterests(Seven, s => s.Slug, ["replication", "backup"]);
        Assert.Equal(
            ["replication", "backup", "design", "seed", "migrate", "perf", "security"],
            ordered.Select(s => s.Slug));
    }

    [Fact]
    public void Unknown_or_duplicate_interests_are_tolerated()
    {
        var ordered = CatalogRules.OrderByInterests(Seven, s => s.Slug, ["nope", "perf", "perf"]);
        Assert.Equal("perf", ordered[0].Slug);
        Assert.Equal(7, ordered.Count);
    }

    [Theory]
    // 无尝试 → 未开始
    [InlineData(new bool[0], new bool[0], new double[0], new long[0], "not_started", 0)]
    // 仅有一轮未完成的终态尝试（失败/取消）→ 未开始
    [InlineData(new[] { false }, new[] { false }, new[] { 40.0 }, new long[] { 6 }, "not_started", 0)]
    // 进行中 → 取该进行中尝试的完成度
    [InlineData(new[] { false }, new[] { true }, new[] { 25.5 }, new long[] { 1 }, "in_progress", 25.5)]
    // 已完成优先于进行中
    [InlineData(new[] { true, false }, new[] { false, true }, new[] { 100.0, 60.0 }, new long[] { 1, 2 }, "completed", 100)]
    // 多轮进行中（历史异常数据）取最新 id
    [InlineData(new[] { false, false }, new[] { true, true }, new[] { 10.0, 30.0 }, new long[] { 3, 5 }, "in_progress", 30)]
    public void MyStatus_rules(bool[] completed, bool[] active, double[] completion, long[] ids, string expectedState, double expectedCompletion)
    {
        var attempts = ids.Select((id, i) => new MyAttempt(id, completed[i], active[i], (decimal)completion[i]));
        var (state, value) = CatalogRules.MyStatus(attempts);
        Assert.Equal(expectedState, state);
        Assert.Equal((decimal)expectedCompletion, value);
    }
}
