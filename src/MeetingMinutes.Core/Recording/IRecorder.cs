using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Core.Recording;

public interface IRecorder : IAsyncDisposable
{
    bool IsRecording { get; }
    Task StartAsync(MeetingSession session, CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}

