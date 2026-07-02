using MeetingMinutes.Core.Configuration;

namespace MeetingMinutes.Core.Detection;

public sealed record MeetingWindowInfo(int ProcessId, string ProcessName, string WindowTitle);

public sealed record MeetingDetectionSnapshot(
    DateTimeOffset CheckedAt,
    bool IsMeetingActive,
    string? MatchedAppName,
    IReadOnlyList<MeetingWindowInfo> Windows)
{
    public static MeetingDetectionSnapshot Inactive(DateTimeOffset checkedAt) =>
        new(checkedAt, false, null, []);
}

public interface IMeetingDetector
{
    MeetingDetectionSnapshot Detect(IReadOnlyList<MeetingAppRule> rules);
}
