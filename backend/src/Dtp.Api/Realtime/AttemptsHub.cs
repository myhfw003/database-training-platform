using Dtp.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Dtp.Api.Realtime;

/// <summary>
/// SignalR Hub 骨架（02 §3 模块表 Realtime、09 §3）：连接需 JWT；每个连接加入 user:{userId} 分组。
/// 具体事件（AttemptReady / CompletionUpdated 等）在 M2/M3 接入。
/// </summary>
[Authorize]
public sealed class AttemptsHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var userId = Context.UserIdentifier;
        if (!string.IsNullOrEmpty(userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        }
        await base.OnConnectedAsync();
    }

    public static string UserGroup(string userId) => $"user:{userId}";
}
