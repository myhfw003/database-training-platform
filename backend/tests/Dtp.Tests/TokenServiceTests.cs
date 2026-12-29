using System.IdentityModel.Tokens.Jwt;
using Dtp.Api.Auth;
using Dtp.Api.Data.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Dtp.Tests;

public class TokenServiceTests
{
    private static TokenService CreateService() => new(Options.Create(new JwtOptions
    {
        Issuer = "dtp-test",
        Audience = "dtp-test",
        SigningKey = new string('k', 48),
        AccessTokenMinutes = 30,
    }));

    [Fact]
    public void SigningKey_shorter_than_32_bytes_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => new TokenService(Options.Create(new JwtOptions
        {
            SigningKey = "short",
        })));
    }

    [Fact]
    public void Access_token_contains_expected_claims_and_validates()
    {
        var service = CreateService();
        var now = DateTimeOffset.UtcNow;
        var user = new User { Id = 42, Username = "alice", DisplayName = "爱丽丝", IsAdmin = true };

        var (token, expiresAt) = service.CreateAccessToken(user, now);
        Assert.Equal(now.AddMinutes(30), expiresAt);

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(token, service.CreateValidationParameters(), out var validated);
        var jwt = Assert.IsType<JwtSecurityToken>(validated);

        Assert.Equal("dtp-test", jwt.Issuer);
        Assert.Contains("dtp-test", jwt.Audiences);
        Assert.Equal("42", principal.FindFirst("sub")?.Value);
        Assert.Equal("alice", principal.FindFirst("preferred_username")?.Value);
        Assert.Equal("爱丽丝", principal.FindFirst("name")?.Value);
        Assert.Equal("true", principal.FindFirst(TokenService.AdminClaim)?.Value);
    }

    [Fact]
    public void Access_token_for_non_admin_has_false_admin_claim()
    {
        var service = CreateService();
        var user = new User { Id = 7, Username = "bob", DisplayName = "bob", IsAdmin = false };
        var (token, _) = service.CreateAccessToken(user, DateTimeOffset.UtcNow);

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(token, service.CreateValidationParameters(), out _);
        Assert.Equal("false", principal.FindFirst(TokenService.AdminClaim)?.Value);
    }

    [Fact]
    public void Expired_token_fails_validation()
    {
        var service = CreateService();
        var user = new User { Id = 1, Username = "u", DisplayName = "u" };
        var (token, _) = service.CreateAccessToken(user, DateTimeOffset.UtcNow.AddHours(-2));
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };

        Assert.Throws<SecurityTokenExpiredException>(() =>
            handler.ValidateToken(token, service.CreateValidationParameters(), out _));
    }

    [Fact]
    public void Token_signed_with_different_key_is_rejected()
    {
        var issuer = CreateService();
        var verifier = new TokenService(Options.Create(new JwtOptions
        {
            Issuer = "dtp-test",
            Audience = "dtp-test",
            SigningKey = new string('x', 48),
        }));
        var (token, _) = issuer.CreateAccessToken(new User { Id = 1, Username = "u", DisplayName = "u" }, DateTimeOffset.UtcNow);
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };

        Assert.ThrowsAny<SecurityTokenException>(() =>
            handler.ValidateToken(token, verifier.CreateValidationParameters(), out _));
    }

    [Fact]
    public void Refresh_tokens_are_random_and_hash_is_deterministic()
    {
        var a = TokenService.GenerateRefreshToken();
        var b = TokenService.GenerateRefreshToken();
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 80); // 64 字节 base64url
        Assert.Equal(TokenService.HashRefreshToken(a), TokenService.HashRefreshToken(a));
        Assert.Equal(64, TokenService.HashRefreshToken(a).Length); // sha256 hex
        Assert.NotEqual(TokenService.HashRefreshToken(a), TokenService.HashRefreshToken(b));
    }
}
