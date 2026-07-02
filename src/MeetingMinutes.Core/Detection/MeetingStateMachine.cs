namespace MeetingMinutes.Core.Detection;

public enum MeetingLifecycleState
{
    Idle,
    Active,
    EndingGracePeriod
}

public sealed record MeetingStateTransition(
    MeetingLifecycleState State,
    bool Started,
    bool Ended,
    DateTimeOffset? ActiveSince,
    DateTimeOffset? LastActiveAt);

public sealed class MeetingStateMachine
{
    private readonly TimeSpan _endGracePeriod;
    private MeetingLifecycleState _state = MeetingLifecycleState.Idle;
    private DateTimeOffset? _activeSince;
    private DateTimeOffset? _lastActiveAt;

    public MeetingStateMachine(TimeSpan endGracePeriod)
    {
        _endGracePeriod = endGracePeriod;
    }

    public MeetingStateTransition Apply(MeetingDetectionSnapshot snapshot)
    {
        var started = false;
        var ended = false;

        if (snapshot.IsMeetingActive)
        {
            if (_state == MeetingLifecycleState.Idle)
            {
                started = true;
                _activeSince = snapshot.CheckedAt;
            }

            _state = MeetingLifecycleState.Active;
            _lastActiveAt = snapshot.CheckedAt;
            return Transition(started, ended);
        }

        if (_state == MeetingLifecycleState.Active)
        {
            _state = MeetingLifecycleState.EndingGracePeriod;
            return Transition(started, ended);
        }

        if (_state == MeetingLifecycleState.EndingGracePeriod &&
            _lastActiveAt is not null &&
            snapshot.CheckedAt - _lastActiveAt >= _endGracePeriod)
        {
            ended = true;
            _state = MeetingLifecycleState.Idle;
            _activeSince = null;
            _lastActiveAt = null;
        }

        return Transition(started, ended);
    }

    private MeetingStateTransition Transition(bool started, bool ended) =>
        new(_state, started, ended, _activeSince, _lastActiveAt);
}

