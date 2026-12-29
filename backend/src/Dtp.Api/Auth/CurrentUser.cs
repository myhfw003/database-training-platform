using System.Security.Claims;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dtp.Api.Auth;

/// <summary>
/// 已通过 JWT 校验的当前用户。每次请求从数据库重新加载用户：
/// 被禁用用户的任何接口一律 403（01 F-01-03），不依赖令牌是否过期。
/// </summary>
public static class CurrentUser
{
    internal const string ItemKey = "dtp.current_user";

    public static User? Get(HttpContext ctx) => ctx.Items.TryGetValue(ItemKey, out var value) ? value as User : null;

    public static User Require(HttpContext ctx) =>
        Get(ctx) ?? throw new InvalidOperationException("当前请求没有已认证用户");
}

/// <summary>位于 UseAuthentication 之后、UseAuthorization 之前的用户加载与禁用拦截中间件。</summary>
public sealed class CurrentUserMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, DtpDbContext db, IOptions<JsonOptions> jsonOptions)
    {
        var principal = ctx.User;
        if (principal.Identity?.IsAuthenticated == true)
        {
            var sub = principal.FindFirstValue("sub") ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!long.TryParse(sub, out var userId))
            {
                await ApiResults.WriteErrorAsync(ctx, StatusCodes.Status401Unauthorized, "unauthorized", "登录状态无效，请重新登录", jsonOptions);
                return;
            }

            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ctx.RequestAborted);
            if (user is null)
            {
                await ApiResults.WriteErrorAsync(ctx, StatusCodes.Status401Unauthorized, "unauthorized", "账号不存在，请重新登录", jsonOptions);
                return;
            }
            if (user.DisabledAt is not null)
            {
                await ApiResults.WriteErrorAsync(ctx, StatusCodes.Status403Forbidden, "user_disabled", "账号已被管理员禁用", jsonOptions);
                return;
            }
            ctx.Items[CurrentUser.ItemKey] = user;
        }

        await next(ctx);
    }
}
