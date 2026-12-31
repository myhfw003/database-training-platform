using Dtp.Api.Auth;

namespace Dtp.Tests;

public class AuthRulesTests
{
    [Theory]
    [InlineData("abc", true)]
    [InlineData("user_01", true)]
    [InlineData("A1234567890123456789012345678901", true)] // 32 位
    [InlineData("ab", false)]                             // 太短
    [InlineData("A12345678901234567890123456789012", false)] // 33 位
    [InlineData("user-01", false)]                        // 连字符
    [InlineData("用户123", false)]                         // 中文
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Username_validation(string? username, bool expected)
    {
        Assert.Equal(expected, AuthRules.IsValidUsername(username));
    }

    [Theory]
    [InlineData("12345678", true)]
    [InlineData("1234567", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Password_validation(string? password, bool expected)
    {
        Assert.Equal(expected, AuthRules.IsValidPassword(password));
    }

    [Fact]
    public void Password_rejects_over_128_chars()
    {
        Assert.False(AuthRules.IsValidPassword(new string('a', 129)));
        Assert.True(AuthRules.IsValidPassword(new string('a', 128)));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("老胡", true)]
    [InlineData("   ", false)]
    public void DisplayName_validation(string? displayName, bool expected)
    {
        Assert.Equal(expected, AuthRules.IsValidDisplayName(displayName));
    }

    [Fact]
    public void Known_scenario_slugs_are_the_seven_scenarios()
    {
        Assert.Equal(7, AuthRules.KnownScenarioSlugs.Length);
        Assert.Equal(
            ["design", "seed", "backup", "migrate", "perf", "security", "replication"],
            AuthRules.KnownScenarioSlugs);
    }

    [Fact]
    public void QuickLogin_test_usernames_use_defaults_when_unset()
    {
        Assert.Equal(
            ["demo", "teacher", "student1", "student2"],
            AuthRules.ParseQuickLoginTestUsernames(null));
    }

    [Fact]
    public void QuickLogin_test_usernames_keep_legacy_demo_first_dedupe_and_skip_invalid()
    {
        Assert.Equal(
            ["demo", "teacher", "student1", "student2"],
            AuthRules.ParseQuickLoginTestUsernames("teacher,student1,student2", "demo"));
        Assert.Equal(
            ["demo2", "alice", "bob"],
            AuthRules.ParseQuickLoginTestUsernames(" alice,bob,bad-name, ,alice ", "demo2"));
    }

    [Fact]
    public void QuickLogin_test_account_metadata_has_defaults()
    {
        Assert.Equal("演示用户", AuthRules.QuickLoginDisplayName("demo"));
        Assert.Equal("学生测试 A", AuthRules.QuickLoginDisplayName("student1"));
        Assert.Equal("custom", AuthRules.QuickLoginDisplayName("custom"));
        Assert.Contains("普通权限", AuthRules.QuickLoginDescription("teacher"));
        Assert.Contains("普通权限", AuthRules.QuickLoginDescription("custom"));
    }
}
