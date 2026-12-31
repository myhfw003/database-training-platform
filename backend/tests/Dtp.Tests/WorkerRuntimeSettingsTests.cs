using Dtp.Worker.Orchestration;

namespace Dtp.Tests;

public class WorkerRuntimeSettingsTests
{
    [Theory]
    [InlineData("{\"MaxActiveAttempts\": 80}", 60, 80)]
    [InlineData("{\"maxActiveAttempts\": 0}", 60, 0)]
    [InlineData("{\"MaxActiveAttempts\": 500}", 60, 500)]
    [InlineData("{\"MaxActiveAttempts\": -1}", 60, 60)]
    [InlineData("{\"MaxActiveAttempts\": 501}", 60, 60)]
    [InlineData("{\"MaxActiveAttempts\": \"80\"}", 60, 60)]
    [InlineData("{\"Other\": true}", 60, 60)]
    [InlineData("{}", 60, 60)]
    public void ParseMaxActiveAttempts_handles_valid_and_invalid_values(string json, int fallback, int expected)
    {
        Assert.Equal(expected, WorkerRuntimeSettings.ParseMaxActiveAttempts(json, fallback));
    }

    [Fact]
    public void ParseMaxActiveAttempts_uses_default_fallback()
    {
        Assert.Equal(WorkerRuntimeSettings.DefaultMaxActiveAttempts, WorkerRuntimeSettings.ParseMaxActiveAttempts("{}"));
    }
}
