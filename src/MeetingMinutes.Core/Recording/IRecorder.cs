using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Core.Recording;

public interface IRecorder : IAsyncDisposable
{
    event EventHandler<RecordingStatusChangedEventArgs>? StatusChanged;

    bool IsRecording { get; }
    IReadOnlyList<string> Warnings { get; }
    Task StartAsync(MeetingSession session, CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}

public sealed class RecordingStatusChangedEventArgs : EventArgs
{
    public RecordingStatusChangedEventArgs(bool isRecording, string message)
    {
        IsRecording = isRecording;
        Message = message;
    }

    public bool IsRecording { get; }
    public string Message { get; }
}
