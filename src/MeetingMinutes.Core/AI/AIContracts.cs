using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Core.AI;

public sealed record ChatMessage(string Role, string Content);

public interface IASRProvider
{
    Task<Transcript> TranscribeAsync(IReadOnlyList<string> audioFiles, CancellationToken cancellationToken = default);
}

public interface ILLMProvider
{
    Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default);
}

public interface IMinutesGenerator
{
    Task<MinutesDocument> GenerateAsync(MeetingSession session, Transcript transcript, CancellationToken cancellationToken = default);
}

public interface IDedaoBrainClient
{
    Task SyncAsync(MeetingSession session, MinutesDocument minutes, CancellationToken cancellationToken = default);
}

