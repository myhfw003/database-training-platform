using System.Text.Json;
using Dtp.Api.Auth;
using Dtp.Api.Common;
using Dtp.Api.Data;
using Dtp.Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Dtp.Api.Admin;

/// <summary>管理员用户管理（01 F-01-03、权限矩阵；路由 A1）。</summary>
public static class AdminEndpoints
{
    public sealed record ResetPasswordRequest(string? NewPassword);

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/admin").RequireAuthorization("Admin");

        group.MapGet("/users", ListUsers);
        group.MapPost("/users/{id:long}/disable", DisableUser);
        group.MapPost("/users/{id:long}/enable", EnableUser);
        group.MapPost("/users/{id:long}/reset-password", ResetPassword);
    }

    private static async Task<IResult> ListUsers(
        string? query,
        int? page,
        int? pageSize,
        DtpDbContext db)
    {
        var pageNumber = Math.Max(1, page ?? 1);
        var size = Math.Clamp(pageSize ?? 20, 1, 100);

        var q = db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var pattern = "%" + query.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(u => EF.Functions.ILike(u.Username, pattern, "\\")
                             || EF.Functions.ILike(u.DisplayName, pattern, "\\"));
        }

        var total = await q.CountAsync();
        var items = await q.OrderBy(u => u.Id)
            .Skip((pageNumber - 1) * size)
            .Take(size)
            .Select(u => new
            {
                id = u.Id,
                username = u.Username,
                displayName = u.DisplayName,
                isAdmin = u.IsAdmin,
                disabled = u.DisabledAt != null,
                disabledAt = u.DisabledAt,
                createdAt = u.CreatedAt,
                updatedAt = u.UpdatedAt,
            })
            .ToListAsync();

        return Results.Json(new { items, total, page = pageNumber, pageSize = size });
    }

    private static async Task<IResult> DisableUser(long id, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        if (me.Id == id)
        {
            return ApiResults.BadRequest("cannot_disable_self", "不能禁用当前登录的管理员账号");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user is null)
        {
            return ApiResults.NotFound("user_not_found", "用户不存在");
        }

        if (user.DisabledAt is null)
        {
            var now = DateTimeOffset.UtcNow;
            user.DisabledAt = now;
            // 禁用后立即吊销 refresh token；已签发的 access token 由 CurrentUserMiddleware 每次请求拦截为 403
            user.RefreshTokenHash = null;
            user.UpdatedAt = now;
            AddEvent(db, me.Id, "user.disable", user.Id, new { user.Username });
            await db.SaveChangesAsync();
        }
        return Results.NoContent();
    }

    private static async Task<IResult> EnableUser(long id, HttpContext ctx, DtpDbContext db)
    {
        var me = CurrentUser.Require(ctx);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user is null)
        {
            return ApiResults.NotFound("user_not_found", "用户不存在");
        }

        if (user.DisabledAt is not null)
        {
            user.DisabledAt = null;
            user.UpdatedAt = DateTimeOffset.UtcNow;
            AddEvent(db, me.Id, "user.enable", user.Id, new { user.Username });
            await db.SaveChangesAsync();
        }
        return Results.NoContent();
    }

    private static async Task<IResult> ResetPassword(
        long id,
        ResetPasswordRequest req,
        HttpContext ctx,
        DtpDbContext db,
        IPasswordHasher<User> hasher)
    {
        var me = CurrentUser.Require(ctx);
        if (!AuthRules.IsValidPassword(req.NewPassword))
        {
            return ApiResults.BadRequest("invalid_password", $"新密码长度需为 {AuthRules.PasswordMinLength}–{AuthRules.PasswordMaxLength} 位");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user is null)
        {
            return ApiResults.NotFound("user_not_found", "用户不存在");
        }

        // 重置密码不解除禁用；吊销 refresh token
        user.PasswordHash = hasher.HashPassword(user, req.NewPassword!);
        user.RefreshTokenHash = null;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        AddEvent(db, me.Id, "user.reset_password", user.Id, new { user.Username });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static void AddEvent(DtpDbContext db, long actorUserId, string action, long targetUserId, object detail)
    {
        db.PlatformEvents.Add(new PlatformEvent
        {
            OccurredAt = DateTimeOffset.UtcNow,
            ActorUserId = actorUserId,
            Action = action,
            TargetType = "user",
            TargetId = targetUserId.ToString(),
            Detail = JsonSerializer.SerializeToDocument(detail),
        });
    }
}
