namespace MeetingMinutes.Core.Meetings;

public sealed class MeetingSession
{
    public string Id { get; init; } = "";
    public string Title { get; set; } = "未命名会议";
    public string MeetingType { get; set; } = "项目会议";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? EndedAt { get; set; }
    public string DirectoryPath { get; init; } = "";
    public List<string> AudioFiles { get; set; } = [];
    public Dictionary<string, string> Metadata { get; set; } = [];
}

public sealed record TranscriptSegment(
    TimeSpan Start,
    TimeSpan End,
    string Speaker,
    string Text,
    double? Confidence = null);

public sealed class Transcript
{
    public List<TranscriptSegment> Segments { get; set; } = [];
}

public sealed class MinutesDocument
{
    public string Title { get; init; } = "";
    public string Markdown { get; init; } = "";
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.Now;
}

