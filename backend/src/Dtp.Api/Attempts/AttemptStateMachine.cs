using Dtp.Api.Data;

namespace Dtp.Api.Attempts;

/// <summary>02 §6.1 状态机中由 API / Worker 触发的迁移规则（纯函数，可单测）。</summary>
public static class AttemptStateMachine
{
    private static readonly AttemptStatus[] ActiveStatuses =
        [AttemptStatus.Queued, AttemptStatus.Provisioning, AttemptStatus.Ready, AttemptStatus.Active];

    public static bool IsActive(AttemptStatus status) => ActiveStatuses.Contains(status);

    public static bool IsTerminal(AttemptStatus status) =>
        status is AttemptStatus.Completed or AttemptStatus.Failed or AttemptStatus.Expired or AttemptStatus.Cancelled;

    /// <summary>用户结束：排队中直接取消；就绪/进行中可结束；准备中与终态不可。</summary>
    public static bool CanUserEnd(AttemptStatus status) =>
        status is AttemptStatus.Queued or AttemptStatus.Ready or AttemptStatus.Active;

    /// <summary>Worker 上报“环境就绪”：仅 Queued / Provisioning 可进入 Ready。</summary>
    public static bool CanBecomeReady(AttemptStatus status) =>
        status is AttemptStatus.Queued or AttemptStatus.Provisioning;

    /// <summary>Worker 上报“准备失败”：仅 Queued / Provisioning 可进入 Failed。</summary>
    public static bool CanProvisionFail(AttemptStatus status) =>
        status is AttemptStatus.Queued or AttemptStatus.Provisioning;

    /// <summary>Ready / Active 才允许终端与 SQL 操作。</summary>
    public static bool CanOperate(AttemptStatus status) =>
        status is AttemptStatus.Ready or AttemptStatus.Active;

    public static bool CanTransition(AttemptStatus from, AttemptStatus to) => (from, to) switch
    {
        (AttemptStatus.Queued, AttemptStatus.Provisioning) => true,
        (AttemptStatus.Queued, AttemptStatus.Cancelled) => true,
        (AttemptStatus.Provisioning, AttemptStatus.Ready) => true,
        (AttemptStatus.Provisioning, AttemptStatus.Failed) => true,
        (AttemptStatus.Ready, AttemptStatus.Active) => true,
        (AttemptStatus.Ready, AttemptStatus.Expired) => true,
        (AttemptStatus.Ready, AttemptStatus.Cancelled) => true,
        (AttemptStatus.Active, AttemptStatus.Completed) => true,
        (AttemptStatus.Active, AttemptStatus.Cancelled) => true,
        (AttemptStatus.Active, AttemptStatus.Expired) => true,
        _ => false,
    };
}
