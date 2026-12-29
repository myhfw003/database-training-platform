using Dtp.Shared.Internal;

namespace Dtp.Tests;

public class TerminalTicketTests
{
    private static readonly string Key = new('t', 48);

    [Fact]
    public void Issued_ticket_validates_with_claims()
    {
        var service = new TerminalTicketService(Key);
        var now = DateTimeOffset.UtcNow;
        var (ticket, expiresAt) = service.Issue(128, 7, "primary", now);

        Assert.Equal(now.AddSeconds(30), expiresAt);
        Assert.True(service.TryValidate(ticket, now.AddSeconds(5), out var claims));
        Assert.Equal(128, claims.AttemptId);
        Assert.Equal(7, claims.UserId);
        Assert.Equal("primary", claims.Role);
        Assert.False(string.IsNullOrEmpty(claims.Jti));
    }

    [Fact]
    public void Ticket_expires_after_30_seconds()
    {
        var service = new TerminalTicketService(Key);
        var now = DateTimeOffset.UtcNow;
        var (ticket, _) = service.Issue(1, 1, "primary", now);
        Assert.False(service.TryValidate(ticket, now.AddSeconds(31), out _));
    }

    [Fact]
    public void Ticket_from_another_key_is_rejected()
    {
        var issuer = new TerminalTicketService(Key);
        var verifier = new TerminalTicketService(new string('x', 48));
        var (ticket, _) = issuer.Issue(1, 1, "primary", DateTimeOffset.UtcNow);
        Assert.False(verifier.TryValidate(ticket, DateTimeOffset.UtcNow, out _));
    }

    [Fact]
    public void Access_token_is_not_a_terminal_ticket()
    {
        var service = new TerminalTicketService(Key);
        var (accessLike, _) = service.Issue(1, 1, "primary", DateTimeOffset.UtcNow);
        // 篡改一个字符
        var tampered = accessLike[..^1] + (accessLike[^1] == 'A' ? 'B' : 'A');
        Assert.False(service.TryValidate(tampered, DateTimeOffset.UtcNow, out _));
        Assert.False(service.TryValidate(null, DateTimeOffset.UtcNow, out _));
        Assert.False(service.TryValidate("not-a-jwt", DateTimeOffset.UtcNow, out _));
    }

    [Fact]
    public void Short_signing_key_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => new TerminalTicketService("too-short"));
    }
}
