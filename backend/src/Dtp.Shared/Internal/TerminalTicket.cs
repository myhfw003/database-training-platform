using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Dtp.Shared.Internal;

/// <summary>终端一次性 ticket（02 §5.1、§10）：30 秒有效，绑定 attemptId、userId、role、purpose=terminal。</summary>
public sealed class TerminalTicketService
{
    public const string PurposeTerminal = "terminal";
    private const string Issuer = "dtp";
    private const string Audience = "dtp-terminal";
    private const string PurposeClaim = "purpose";
    private const string AttemptClaim = "attempt_id";
    private const string UserClaim = "user_id";
    private const string RoleClaim = "role";

    private readonly SigningCredentials _signing;
    private readonly TokenValidationParameters _validation;
    private readonly JsonWebTokenHandler _handler = new();

    public TerminalTicketService(string signingKey)
    {
        if (string.IsNullOrEmpty(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
        {
            throw new InvalidOperationException("终端 ticket 签名密钥至少 32 字节");
        }
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        _signing = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        _validation = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = Issuer,
            ValidateAudience = true,
            ValidAudience = Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = key,
            ClockSkew = TimeSpan.Zero,
        };
    }

    public TimeSpan Lifetime { get; } = TimeSpan.FromSeconds(30);

    public (string Ticket, DateTimeOffset ExpiresAt) Issue(long attemptId, long userId, string role, DateTimeOffset now)
    {
        var expires = now.Add(Lifetime);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = _signing,
            Claims = new Dictionary<string, object>
            {
                [PurposeClaim] = PurposeTerminal,
                [AttemptClaim] = attemptId.ToString(),
                [UserClaim] = userId.ToString(),
                [RoleClaim] = role,
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
            },
        };
        return (_handler.CreateToken(descriptor), expires);
    }

    public bool TryValidate(string? ticket, DateTimeOffset now, out TerminalTicketClaims claims)
    {
        claims = default;
        if (string.IsNullOrWhiteSpace(ticket)) return false;
        try
        {
            var result = _handler.ValidateTokenAsync(ticket, _validation).GetAwaiter().GetResult();
            if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt) return false;
            if (!jwt.TryGetPayloadValue<string>(PurposeClaim, out var purpose) || purpose != PurposeTerminal) return false;
            if (!jwt.TryGetPayloadValue<string>(AttemptClaim, out var attemptText) || !long.TryParse(attemptText, out var attemptId)) return false;
            if (!jwt.TryGetPayloadValue<string>(UserClaim, out var userText) || !long.TryParse(userText, out var userId)) return false;
            if (!jwt.TryGetPayloadValue<string>(RoleClaim, out var role) || string.IsNullOrEmpty(role)) return false;
            if (jwt.ValidTo < now.UtcDateTime) return false;
            claims = new TerminalTicketClaims(attemptId, userId, role, jwt.Id ?? "");
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public readonly record struct TerminalTicketClaims(long AttemptId, long UserId, string Role, string Jti);
