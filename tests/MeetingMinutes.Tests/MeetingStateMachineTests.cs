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

        var transition = machine.Apply(new MeetingDetectionSnapshot(now, true, "TencentMeeting", []));

        Assert.True(transition.Started);
        Assert.False(transition.Ended);
        Assert.False(transition.Recovered);
        Assert.Equal(MeetingLifecycleState.Active, transition.State);
    }

    [Fact]
    public void Apply_Ends_AfterGracePeriod()
    {
        var machine = new MeetingStateMachine(TimeSpan.FromSeconds(60));
        var now = DateTimeOffset.Parse("2026-07-02T10:00:00+08:00");

        machine.Apply(new MeetingDetectionSnapshot(now, true, "DingTalkMeeting", []));
        machine.Apply(MeetingDetectionSnapshot.Inactive(now.AddSeconds(10)));
        var transition = machine.Apply(MeetingDetectionSnapshot.Inactive(now.AddSeconds(61)));

        Assert.True(transition.Ended);
        Assert.False(transition.Started);
        Assert.False(transition.Recovered);
        Assert.Equal(MeetingLifecycleState.Idle, transition.State);
    }

    [Fact]
    public void Apply_Recovers_WhenActiveReturnsDuringGracePeriod()
    {
        var machine = new MeetingStateMachine(TimeSpan.FromSeconds(60));
        var now = DateTimeOffset.Parse("2026-07-02T10:00:00+08:00");

        machine.Apply(new MeetingDetectionSnapshot(now, true, "TencentMeeting", []));
        machine.Apply(MeetingDetectionSnapshot.Inactive(now.AddSeconds(10)));
        var transition = machine.Apply(new MeetingDetectionSnapshot(now.AddSeconds(20), true, "TencentMeeting", []));

        Assert.False(transition.Started);
        Assert.False(transition.Ended);
        Assert.True(transition.Recovered);
        Assert.Equal(MeetingLifecycleState.Active, transition.State);
    }
}

