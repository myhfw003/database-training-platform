using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Auth;

public static class AuthEndpoints
{
    public sealed record RegisterRequest(string? Username, string? Password, string? DisplayName);
    public sealed record LoginRequest(string? Username, string? Password);
    public sealed record RefreshRequest(string? RefreshToken);
    public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
    public sealed record UpdateInterestsRequest(string[]? Interests);
    public sealed record QuickLoginRequest(string? Username);

    public sealed record UserDto(long Id, string Username, string DisplayName, bool IsAdmin, string[] Interests);
    public sealed record TokenResponse(
        string AccessToken,
        DateTimeOffset AccessTokenExpiresAt,
        string RefreshToken,
        UserDto User);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth");

        group.MapPost("/register", Register).AllowAnonymous();
        group.MapPost("/login", Login).AllowAnonymous();
        group.MapGet("/quick-login/accounts", QuickLoginAccounts).AllowAnonymous();
        group.MapPost("/quick-login", QuickLogin).AllowAnonymous();
        group.MapPost("/refresh", Refresh).AllowAnonymous();
        group.MapPost("/logout", Logout);
        group.MapPost("/change-password", ChangePassword);
        group.MapGet("/me", Me);
        group.MapPut("/interests", UpdateInterests);
    }

    private static async Task<IResult> Register(
        RegisterRequest req,
        DtpDbContext db,
        IPasswordHasher<User> hasher,
        TokenService tokens,
        ILogger<Program> logger)
    {
        var username = req.Username?.Trim() ?? "";
        if (!AuthRules.IsValidUsername(username))
        {
            return ApiResults.BadRequest("invalid_username", "用户名需为 3–32 位字母、数字或下划线");
        }
        if (!AuthRules.IsValidPassword(req.Password))
        {
            return ApiResults.BadRequest("invalid_password", $"密码长度需为 {AuthRules.PasswordMinLength}–{AuthRules.PasswordMaxLength} 位");
        }
        if (!AuthRules.IsValidDisplayName(req.DisplayName))
        {
            return ApiResults.BadRequest("invalid_display_name", $"展示名长度需为 1–{AuthRules.DisplayNameMaxLength} 位");
        }

        // 用户名大小写不敏感的唯一性：统一按原样存储，查重比较小写
        var exists = await db.Users.AnyAsync(u => u.Username.ToLower() == username.ToLower());
        if (exists)
        {
            return ApiResults.Conflict("username_taken", "用户名已被占用，请换一个");
        }

        var now = DateTimeOffset.UtcNow;
        var user = new User
        {
            Username = username,
            DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? username : req.DisplayName.Trim(),
            IsAdmin = false,
            Interests = [],
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.PasswordHash = hasher.HashPassword(user, req.Password!);

        var refreshToken = TokenService.GenerateRefreshToken();
        user.RefreshTokenHash = TokenService.HashRefreshToken(refreshToken);

        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // 并发注册同一用户名时由唯一索引兜底
            return ApiResults.Conflict("username_taken", "用户名已被占用，请换一个");
        }
        logger.LogInformation("user registered {UserId} {Username}", user.Id, user.Username);

        return Results.Json(BuildTokenResponse(tokens, user, refreshToken, now), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> Login(
        LoginRequest req,
        DtpDbContext db,
        IPasswordHasher<User> hasher,
        TokenService tokens)
    {
        var username = req.Username?.Trim() ?? "";
        var password = req.Password ?? "";
        if (username.Length == 0 || password.Length == 0)
        {
            return ApiResults.BadRequest("invalid_request", "请输入用户名和密码");
        }

        var lower = username.ToLower();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == lower);
        if (user is null)
        {
            return ApiResults.Unauthorized("invalid_credentials", "用户名或密码错误");
        }

        var verify = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verify == PasswordVerificationResult.Failed)
        {
            return ApiResults.Unauthorized("invalid_credentials", "用户名或密码错误");
        }
        if (user.DisabledAt is not null)
        {
            return ApiResults.Forbidden("user_disabled", "账号已被管理员禁用");
        }

        var now = DateTimeOffset.UtcNow;
        var refreshToken = TokenService.GenerateRefreshToken();
        user.RefreshTokenHash = TokenService.HashRefreshToken(refreshToken);
        user.UpdatedAt = now;
        if (verify == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, password);
        }
        await db.SaveChangesAsync();

        return Results.Json(BuildTokenResponse(tokens, user, refreshToken, now));
    }

    private static bool QuickLoginEnabled(IConfiguration config) =>
        bool.TryParse(config["QuickLogin:Enabled"], out var enabled) && enabled;

    private static string QuickLoginAdminUsername(IConfiguration config) =>
        (config["QuickLogin:AdminUsername"] ?? config["BootstrapAdmin:Username"] ?? "admin").Trim();

    private static string QuickLoginDemoUsername(IConfiguration config) =>
        (config["QuickLogin:DemoUsername"] ?? "demo").Trim();

    private static string[] QuickLoginTestUsernames(IConfiguration config) =>
        AuthRules.ParseQuickLoginTestUsernames(config["QuickLogin:TestUsernames"], QuickLoginDemoUsername(config));

    /// <summary>快捷登录账号列表（仅当 QuickLogin:Enabled=true 时返回，不泄露口令）。</summary>
    private static async Task<IResult> QuickLoginAccounts(IConfiguration config, DtpDbContext db)
    {
        if (!QuickLoginEnabled(config)) return Results.Json(Array.Empty<object>());
        var names = new[] { QuickLoginAdminUsername(config) }
            .Concat(QuickLoginTestUsernames(config))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var users = await db.Users.AsNoTracking()
            .Where(u => names.Contains(u.Username) && u.DisabledAt == null)
            .ToListAsync();
        var list = new List<object>();
        foreach (var name in names)
        {
            var user = users.FirstOrDefault(u => u.Username.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (user is null) continue;
            list.Add(new
            {
                username = user.Username,
                displayName = user.DisplayName,
                role = user.IsAdmin ? "admin" : "user",
                description = user.IsAdmin ? "管理员（可进入管理端）" : AuthRules.QuickLoginDescription(user.Username),
            });
        }
        return Results.Json(list);
    }

    /// <summary>一键登录指定快捷账号（仅允许配置的管理员与测试账号，且受 QuickLogin:Enabled 开关控制）。</summary>
    private static async Task<IResult> QuickLogin(QuickLoginRequest req, IConfiguration config, DtpDbContext db, TokenService tokens)
    {
        if (!QuickLoginEnabled(config))
        {
            return ApiResults.NotFound("quick_login_disabled", "快捷登录未开启");
        }
        var requested = req.Username?.Trim() ?? "";
        var allowed = new[] { QuickLoginAdminUsername(config) }.Concat(QuickLoginTestUsernames(config)).ToArray();
        if (!allowed.Any(a => string.Equals(a, requested, StringComparison.OrdinalIgnoreCase)))
        {
            return ApiResults.Forbidden("quick_login_not_allowed", "该账号不允许快捷登录");
        }
        var lower = requested.ToLower();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == lower);
        if (user is null)
        {
            return ApiResults.NotFound("quick_login_user_missing", "快捷登录账号不存在");
        }
        if (user.DisabledAt is not null)
        {
            return ApiResults.Forbidden("user_disabled", "账号已被管理员禁用");
        }
        var now = DateTimeOffset.UtcNow;
        var refreshToken = TokenService.GenerateRefreshToken();
        user.RefreshTokenHash = TokenService.HashRefreshToken(refreshToken);
        user.UpdatedAt = now;
        await db.SaveChangesAsync();
        return Results.Json(BuildTokenResponse(tokens, user, refreshToken, now));
    }

    private static async Task<IResult> Refresh(RefreshRequest req, DtpDbContext db, TokenService tokens)
    {
        if (string.IsNullOrWhiteSpace(req.RefreshToken))
        {
            return ApiResults.BadRequest("invalid_request", "缺少 refreshToken");
        }
        var hash = TokenService.HashRefreshToken(req.RefreshToken);
        var user = await db.Users.FirstOrDefaultAsync(u => u.RefreshTokenHash == hash);
        if (user is null)
        {
            return ApiResults.Unauthorized("refresh_invalid", "登录已过期，请重新登录");
        }
        if (user.DisabledAt is not null)
        {
            return ApiResults.Forbidden("user_disabled", "账号已被管理员禁用");
        }

        // refresh token 轮换：旧的立即失效
        var now = DateTimeOffset.UtcNow;
        var refreshToken = TokenService.GenerateRefreshToken();
        user.RefreshTokenHash = TokenService.HashRefreshToken(refreshToken);
        user.UpdatedAt = now;
        await db.SaveChangesAsync();

        return Results.Json(BuildTokenResponse(tokens, user, refreshToken, now));
    }

    private static async Task<IResult> Logout(HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == me.Id);
        if (user is not null && user.RefreshTokenHash is not null)
        {
            user.RefreshTokenHash = null;
            user.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        return Results.NoContent();
    }

    private static async Task<IResult> ChangePassword(ChangePasswordRequest req, HttpContext ctx, DtpDbContext db, IPasswordHasher<User> hasher)
    {
        var me = CurrentUser.Require(ctx);
        if (string.IsNullOrEmpty(req.CurrentPassword))
        {
            return ApiResults.BadRequest("invalid_request", "请输入当前密码");
        }
        if (!AuthRules.IsValidPassword(req.NewPassword))
        {
            return ApiResults.BadRequest("invalid_password", $"新密码长度需为 {AuthRules.PasswordMinLength}–{AuthRules.PasswordMaxLength} 位");
        }
        if (req.CurrentPassword == req.NewPassword)
        {
            return ApiResults.BadRequest("password_unchanged", "新密码不能与当前密码相同");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == me.Id);
        if (user is null)
        {
            return ApiResults.Unauthorized("unauthorized", "账号不存在");
        }
        var verify = hasher.VerifyHashedPassword(user, user.PasswordHash, req.CurrentPassword);
        if (verify == PasswordVerificationResult.Failed)
        {
            return ApiResults.BadRequest("current_password_incorrect", "当前密码不正确");
        }

        user.PasswordHash = hasher.HashPassword(user, req.NewPassword!);
        // 改密后使现有 refresh token 失效，需重新登录
        user.RefreshTokenHash = null;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static IResult Me(HttpContext ctx)
    {
        var me = CurrentUser.Require(ctx);
        return Results.Json(ToDto(me));
    }

    private static async Task<IResult> UpdateInterests(UpdateInterestsRequest req, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var interests = (req.Interests ?? []).Distinct().ToArray();
        var unknown = interests.Where(i => !AuthRules.KnownScenarioSlugs.Contains(i)).ToArray();
        if (unknown.Length > 0)
        {
            return ApiResults.BadRequest("invalid_interests", $"未知的场景标识：{string.Join(", ", unknown)}");
        }
        if (interests.Length > AuthRules.KnownScenarioSlugs.Length)
        {
            return ApiResults.BadRequest("invalid_interests", "感兴趣的领域数量超出范围");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == me.Id);
        if (user is null)
        {
            return ApiResults.Unauthorized("unauthorized", "账号不存在");
        }
        user.Interests = interests;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return Results.Json(ToDto(user));
    }

    private static TokenResponse BuildTokenResponse(TokenService tokens, User user, string refreshToken, DateTimeOffset now)
    {
        var (accessToken, expiresAt) = tokens.CreateAccessToken(user, now);
        return new TokenResponse(accessToken, expiresAt, refreshToken, ToDto(user));
    }

    public static UserDto ToDto(User user) =>
        new(user.Id, user.Username, user.DisplayName, user.IsAdmin, user.Interests);
}
