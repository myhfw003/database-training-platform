using Dtp.Api.Attempts;
using Dtp.Api.Data;

namespace Dtp.Tests;

public class AttemptStateMachineTests
{
    [Theory]
    // 允许的迁移（02 §6.1）
    [InlineData(AttemptStatus.Queued, AttemptStatus.Provisioning, true)]
    [InlineData(AttemptStatus.Queued, AttemptStatus.Cancelled, true)]
    [InlineData(AttemptStatus.Provisioning, AttemptStatus.Ready, true)]
    [InlineData(AttemptStatus.Provisioning, AttemptStatus.Failed, true)]
    [InlineData(AttemptStatus.Ready, AttemptStatus.Active, true)]
    [InlineData(AttemptStatus.Ready, AttemptStatus.Expired, true)]
    [InlineData(AttemptStatus.Ready, AttemptStatus.Cancelled, true)]
    [InlineData(AttemptStatus.Active, AttemptStatus.Completed, true)]
    [InlineData(AttemptStatus.Active, AttemptStatus.Cancelled, true)]
    [InlineData(AttemptStatus.Active, AttemptStatus.Expired, true)]
    // 不允许
    [InlineData(AttemptStatus.Queued, AttemptStatus.Ready, false)]
    [InlineData(AttemptStatus.Queued, AttemptStatus.Active, false)]
    [InlineData(AttemptStatus.Provisioning, AttemptStatus.Cancelled, false)]
    [InlineData(AttemptStatus.Provisioning, AttemptStatus.Active, false)]
    [InlineData(AttemptStatus.Ready, AttemptStatus.Completed, false)]
    [InlineData(AttemptStatus.Ready, AttemptStatus.Failed, false)]
    [InlineData(AttemptStatus.Active, AttemptStatus.Ready, false)]
    [InlineData(AttemptStatus.Completed, AttemptStatus.Active, false)]
    [InlineData(AttemptStatus.Failed, AttemptStatus.Ready, false)]
    [InlineData(AttemptStatus.Cancelled, AttemptStatus.Active, false)]
    [InlineData(AttemptStatus.Expired, AttemptStatus.Active, false)]
    public void Transitions_follow_state_machine(AttemptStatus from, AttemptStatus to, bool expected)
    {
        Assert.Equal(expected, AttemptStateMachine.CanTransition(from, to));
    }

    [Theory]
    [InlineData(AttemptStatus.Queued, true)]
    [InlineData(AttemptStatus.Provisioning, true)]
    [InlineData(AttemptStatus.Ready, true)]
    [InlineData(AttemptStatus.Active, true)]
    [InlineData(AttemptStatus.Completed, false)]
    [InlineData(AttemptStatus.Failed, false)]
    [InlineData(AttemptStatus.Expired, false)]
    [InlineData(AttemptStatus.Cancelled, false)]
    public void Active_and_terminal_classification(AttemptStatus status, bool active)
    {
        Assert.Equal(active, AttemptStateMachine.IsActive(status));
        Assert.Equal(!active, AttemptStateMachine.IsTerminal(status));
    }

    [Theory]
    [InlineData(AttemptStatus.Queued, true)]
    [InlineData(AttemptStatus.Ready, true)]
    [InlineData(AttemptStatus.Active, true)]
    [InlineData(AttemptStatus.Provisioning, false)]
    [InlineData(AttemptStatus.Completed, false)]
    [InlineData(AttemptStatus.Cancelled, false)]
    public void User_can_end_only_queued_ready_or_active(AttemptStatus status, bool expected)
    {
        Assert.Equal(expected, AttemptStateMachine.CanUserEnd(status));
    }

    [Theory]
    [InlineData(AttemptStatus.Ready, true)]
    [InlineData(AttemptStatus.Active, true)]
    [InlineData(AttemptStatus.Queued, false)]
    [InlineData(AttemptStatus.Provisioning, false)]
    [InlineData(AttemptStatus.Expired, false)]
    public void Operate_requires_ready_or_active(AttemptStatus status, bool expected)
    {
        Assert.Equal(expected, AttemptStateMachine.CanOperate(status));
    }
}
