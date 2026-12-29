using System.Collections.Concurrent;
using System.Net;
using Dtp.Api.Auth;

namespace Dtp.Api.Common;

/// <summary>
/// 防滥用限流（公测 P0）：注册/登录按 IP、上传/建实验/执行 SQL 按用户做固定窗口限流，超限返回 429 + Retry-After。
/// 单实例内存实现；多实例部署需换为共享存储（Redis）或网关限流。
/// </summary>
public sealed class AbuseRateLimitMiddleware
{
    private readonly RequestDelegate _next;
    private readonly bool _enabled;
    private readonly bool _trustForwardedHeaders;
    private readonly int _authLimit;
    private readonly int _uploadLimit;
    private readonly int _attemptCreateLimit;
    private readonly int _sqlLimit;
    private readonly int _terminalLimit;

    private sealed class Window
    {
        public DateTimeOffset Start;
        public int Count;
    }

    private sealed record Rule(string KeyPrefix, bool PerUser, int Limit, TimeSpan Period);

    private static readonly ConcurrentDictionary<string, Window> Windows = new();
    private static long _calls;
    private static readonly TimeSpan MaxPeriod = TimeSpan.FromHours(1);

    public AbuseRateLimitMiddleware(RequestDelegate next, IConfiguration config)
    {
        _next = next;
        _enabled = !string.Equals(config["Security:RateLimitEnabled"], "false", StringComparison.OrdinalIgnoreCase);
        _trustForwardedHeaders = string.Equals(config["Api:TrustForwardedHeaders"], "true", StringComparison.OrdinalIgnoreCase);
        // 默认值兼顾机房 NAT 同出口 IP 的整班同时登录/注册（约 50–100 人）
        _authLimit = ReadInt(config, "Security:RateLimit:AuthPer5Min", 100);
        _uploadLimit = ReadInt(config, "Security:RateLimit:UploadPerHour", 20);
        _attemptCreateLimit = ReadInt(config, "Security:RateLimit:AttemptCreatePer10Min", 30);
        _sqlLimit = ReadInt(config, "Security:RateLimit:SqlPerMin", 300);
        _terminalLimit = ReadInt(config, "Security:RateLimit:TerminalPerMin", 120);
    }

    private static int ReadInt(IConfiguration config, string key, int fallback) =>
        int.TryParse(config[key], out var v) && v > 0 ? v : fallback;

    public static void ResetForTests() => Windows.Clear();

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (!_enabled || !HttpMethods.IsPost(ctx.Request.Method))
        {
            await _next(ctx);
            return;
        }

        var rule = MatchRule(ctx.Request.Path);
        if (rule is null)
        {
            await _next(ctx);
            return;
        }

        var subject = rule.PerUser ? UserSubject(ctx) : null;
        var key = rule.KeyPrefix + ":" + (subject ?? ClientIp(ctx));
        if (!TryAcquire(key, rule, out var retryAfter))
        {
            ctx.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
            await ApiResults.WriteErrorAsync(ctx, StatusCodes.Status429TooManyRequests, "rate_limited",
                $"请求过于频繁，请 {Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))} 秒后再试");
            return;
        }
        await _next(ctx);
    }

    private Rule? MatchRule(PathString path)
    {
        var p = path.Value ?? "";
        if (p.Equals("/api/v1/auth/register", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/api/v1/auth/login", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/api/v1/auth/refresh", StringComparison.OrdinalIgnoreCase)
            || p.Equals("/api/v1/auth/change-password", StringComparison.OrdinalIgnoreCase))
        {
            return new Rule("auth-ip", false, _authLimit, TimeSpan.FromMinutes(5));
        }
        if (p.Equals("/api/v1/packages", StringComparison.OrdinalIgnoreCase))
        {
            return new Rule("upload-user", true, _uploadLimit, TimeSpan.FromHours(1));
        }
        if (p.Equals("/api/v1/attempts", StringComparison.OrdinalIgnoreCase))
        {
            return new Rule("attempt-create-user", true, _attemptCreateLimit, TimeSpan.FromMinutes(10));
        }
        // /api/v1/attempts/{id}/sql 与 /api/v1/attempts/{id}/terminal-ticket
        if (p.StartsWith("/api/v1/attempts/", StringComparison.OrdinalIgnoreCase))
        {
            if (p.EndsWith("/sql", StringComparison.OrdinalIgnoreCase))
            {
                return new Rule("sql-user", true, _sqlLimit, TimeSpan.FromMinutes(1));
            }
            if (p.EndsWith("/terminal-ticket", StringComparison.OrdinalIgnoreCase))
            {
                return new Rule("terminal-user", true, _terminalLimit, TimeSpan.FromMinutes(1));
            }
        }
        return null;
    }

    private string ClientIp(HttpContext ctx)
    {
        if (_trustForwardedHeaders)
        {
            var xff = ctx.Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrWhiteSpace(xff))
            {
                var first = xff.Split(',')[0].Trim();
                if (IPAddress.TryParse(first, out var parsed))
                {
                    return parsed.ToString();
                }
            }
        }
        return ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    private static string? UserSubject(HttpContext ctx)
    {
        var user = CurrentUser.Get(ctx);
        return user is not null ? "u" + user.Id : null;
    }

    private static bool TryAcquire(string key, Rule rule, out TimeSpan retryAfter)
    {
        var now = DateTimeOffset.UtcNow;
        if (Interlocked.Increment(ref _calls) % 1024 == 0)
        {
            Sweep(now);
        }

        var window = Windows.GetOrAdd(key, _ => new Window { Start = now });
        lock (window)
        {
            if (now - window.Start >= rule.Period)
            {
                window.Start = now;
                window.Count = 0;
            }
            if (window.Count >= rule.Limit)
            {
                retryAfter = window.Start + rule.Period - now;
                return false;
            }
            window.Count++;
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    private static void Sweep(DateTimeOffset now)
    {
        foreach (var kv in Windows)
        {
            var expired = false;
            lock (kv.Value)
            {
                expired = now - kv.Value.Start > MaxPeriod;
            }
            if (expired)
            {
                Windows.TryRemove(kv.Key, out _);
            }
        }
    }
}
