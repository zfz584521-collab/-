using MeetingMinutes.Core.Detection;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class MeetingStateMachineTests
{
    [Fact]
    public void Apply_Starts_WhenActiveSnapshotArrives()
    {
        var machine = new MeetingStateMachine(TimeSpan.FromSeconds(60));
        var now = DateTimeOffset.Parse("2026-07-02T10:00:00+08:00");

        var transition = machine.Apply(new MeetingDetectionSnapshot(now, true, "腾讯会议", []));

        Assert.True(transition.Started);
        Assert.False(transition.Ended);
        Assert.Equal(MeetingLifecycleState.Active, transition.State);
    }

    [Fact]
    public void Apply_Ends_AfterGracePeriod()
    {
        var machine = new MeetingStateMachine(TimeSpan.FromSeconds(60));
        var now = DateTimeOffset.Parse("2026-07-02T10:00:00+08:00");

        machine.Apply(new MeetingDetectionSnapshot(now, true, "钉钉会议", []));
        machine.Apply(MeetingDetectionSnapshot.Inactive(now.AddSeconds(10)));
        var transition = machine.Apply(MeetingDetectionSnapshot.Inactive(now.AddSeconds(61)));

        Assert.True(transition.Ended);
        Assert.Equal(MeetingLifecycleState.Idle, transition.State);
    }
}

