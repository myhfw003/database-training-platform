using Dtp.Shared.Completion;

namespace Dtp.Tests;

public class CompletionCalculatorTests
{
    [Fact]
    public void No_hints_met_fraction_of_weight()
    {
        var cps = new[]
        {
            new CompletionCalculator.Checkpoint(0.3f, true, false),
            new CompletionCalculator.Checkpoint(0.7f, false, false),
        };
        Assert.Equal(30.0m, CompletionCalculator.Compute(cps, 0.5m));
    }

    [Fact]
    public void Hint_penalty_halves_contribution_of_that_checkpoint()
    {
        var cps = new[]
        {
            new CompletionCalculator.Checkpoint(0.5f, true, true),
            new CompletionCalculator.Checkpoint(0.5f, true, false),
        };
        // 0.5*0.5 + 0.5*1 = 0.75
        Assert.Equal(75.0m, CompletionCalculator.Compute(cps, 0.5m));
    }

    [Fact]
    public void Hint_penalty_zero_means_hint_forfeits_contribution()
    {
        var cps = new[] { new CompletionCalculator.Checkpoint(1f, true, true) };
        Assert.Equal(0.0m, CompletionCalculator.Compute(cps, 0m));
    }

    [Fact]
    public void All_met_without_hints_is_100()
    {
        var cps = new[]
        {
            new CompletionCalculator.Checkpoint(1f, true, false),
            new CompletionCalculator.Checkpoint(2f, true, false),
            new CompletionCalculator.Checkpoint(7f, true, false),
        };
        Assert.Equal(100.0m, CompletionCalculator.Compute(cps, 0.5m));
    }

    [Fact]
    public void No_checkpoints_or_zero_weight_is_zero()
    {
        Assert.Equal(0m, CompletionCalculator.Compute([], 0.5m));
        Assert.Equal(0m, CompletionCalculator.Compute([new CompletionCalculator.Checkpoint(0f, true, false)], 0.5m));
    }

    [Fact]
    public void Rounds_to_one_decimal_half_away_from_zero()
    {
        var cps = new[]
        {
            new CompletionCalculator.Checkpoint(1f, true, false),
            new CompletionCalculator.Checkpoint(1f, true, true),
            new CompletionCalculator.Checkpoint(1f, false, false),
        };
        // (1 + 0.5) / 3 = 50.0
        Assert.Equal(50.0m, CompletionCalculator.Compute(cps, 0.5m));
        // 1/16 * 100 = 6.25 -> 6.3
        var cps2 = new[]
        {
            new CompletionCalculator.Checkpoint(1f, true, false),
            new CompletionCalculator.Checkpoint(15f, false, false),
        };
        Assert.Equal(6.3m, CompletionCalculator.Compute(cps2, 0.5m));
    }

    [Fact]
    public void Contribution_matches_total_formula()
    {
        Assert.Equal(25.0m, CompletionCalculator.Contribution(1m, 4m, true, false, 0.5m));
        Assert.Equal(12.5m, CompletionCalculator.Contribution(1m, 4m, true, true, 0.5m));
        Assert.Equal(0m, CompletionCalculator.Contribution(1m, 4m, false, false, 0.5m));
    }
}
