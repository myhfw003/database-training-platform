using Microsoft.AspNetCore.SignalR;

namespace Dtp.Api.Realtime;

/// <summary>SignalR 事件推送（09 §4 事件列表）；按用户分组 user:{id}。</summary>
public interface IRealtimeNotifier
{
    Task ToUserAsync(long userId, string eventName, object payload, CancellationToken ct = default);
}

public sealed class SignalRNotifier(IHubContext<AttemptsHub> hub) : IRealtimeNotifier
{
    public Task ToUserAsync(long userId, string eventName, object payload, CancellationToken ct = default) =>
        hub.Clients.Group(AttemptsHub.UserGroup(userId.ToString())).SendAsync(eventName, payload, ct);
}

public static class RealtimeEvents
{
    public const string AttemptReady = "AttemptReady";
    public const string AttemptFailed = "AttemptFailed";
    public const string AttemptExpired = "AttemptExpired";
    public const string AttemptCompleted = "AttemptCompleted";
    public const string QueuePositionChanged = "QueuePositionChanged";
    public const string CompletionUpdated = "CompletionUpdated";
    public const string TopologyChanged = "TopologyChanged";
}
