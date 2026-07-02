using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class PlaceholderAsrProvider : IASRProvider
{
    public Task<Transcript> TranscribeAsync(IReadOnlyList<string> audioFiles, CancellationToken cancellationToken = default)
    {
        var transcript = new Transcript
        {
            Segments =
            {
                new TranscriptSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5), "Speaker 1", "ASR 尚未接入，此处为占位转写。")
            }
        };

        return Task.FromResult(transcript);
    }
}

