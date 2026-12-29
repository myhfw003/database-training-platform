using Dtp.Shared;

namespace Dtp.Tests;

public class SecretRulesTests
{
    [Fact]
    public void Accepts_StrongRandomHexKey()
    {
        SecretRules.EnsureStrong("Jwt:SigningKey", new string('a', 64));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short-key")]
    [InlineData("dtp-development-only-signing-key-change-me-32bytes")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789example")]
    public void Rejects_WeakOrPlaceholder(string value)
    {
        Assert.Throws<InvalidOperationException>(() => SecretRules.EnsureStrong("Jwt:SigningKey", value));
    }
}
