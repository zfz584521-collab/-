namespace MeetingMinutes.Core.Meetings;

public interface IMeetingSessionStore
{
    MeetingSession CreateSession(string meetingType, DateTimeOffset startedAt);
    void SaveMetadata(MeetingSession session);
    string SaveMinutes(MeetingSession session, MinutesDocument minutes, MinutesExportFormat exportFormat = MinutesExportFormat.Word);
    IReadOnlyList<MeetingSessionSummary> ListRecentSessions(int count);
    MeetingSession? LoadSession(string sessionId);
    MinutesDocument? LoadMinutes(MeetingSession session);
    MeetingSessionDetails? LoadDetails(string sessionId);
}

public enum MinutesExportFormat
{
    Word,
    Pdf
}

public sealed record MeetingSessionSummary(
    string Id,
    string Title,
    string MeetingType,
    DateTimeOffset StartedAt,
    bool HasMinutes,
    string DirectoryPath,
    MeetingDeliveryStatus DeliveryStatus,
    string? DeliveryFailureReason,
    MeetingAudioStatus AudioStatus,
    int AudioFileCount,
    int MissingAudioFileCount,
    int PossiblySilentAudioFileCount)
{
    public string DeliveryStatusText =>
        DeliveryStatus switch
        {
            MeetingDeliveryStatus.Succeeded => "发送成功",
            MeetingDeliveryStatus.Failed => "发送失败",
            _ => "未发送"
        };

    public string AudioStatusText =>
        AudioStatus switch
        {
            MeetingAudioStatus.Available => $"音频正常（{AudioFileCount} 个）",
            MeetingAudioStatus.Missing => $"音频缺失（{MissingAudioFileCount}/{AudioFileCount}）",
            MeetingAudioStatus.PossiblySilent => $"可能无有效音频（{PossiblySilentAudioFileCount}/{AudioFileCount}）",
            _ => "无音频"
        };

    public string DisplayText =>
        $"{StartedAt:yyyy-MM-dd HH:mm} | {Title} | {(HasMinutes ? "有纪要" : "无纪要")} | {DeliveryStatusText} | {AudioStatusText}";
}

public sealed record MeetingSessionDetails(
    MeetingSessionSummary Summary,
    IReadOnlyList<MeetingAudioFileDetail> AudioFiles,
    IReadOnlyList<MeetingDeliveryRecordDetail> DeliveryRecords);

public sealed record MeetingAudioFileDetail(
    string Path,
    string FileName,
    bool Exists,
    long? SizeBytes,
    MeetingAudioFileStatus Status)
{
    public string StatusText =>
        Status switch
        {
            MeetingAudioFileStatus.Available => $"正常（{SizeBytes} 字节）",
            MeetingAudioFileStatus.Missing => "文件缺失",
            MeetingAudioFileStatus.PossiblySilent => $"可能无有效音频（{SizeBytes} 字节）",
            _ => "未知"
        };
}

public sealed record MeetingDeliveryRecordDetail(
    string TargetName,
    string Type,
    bool Success,
    int PartIndex,
    int PartCount,
    string? Error,
    DateTimeOffset? SentAt,
    string? AttemptId,
    bool IsLatestAttempt)
{
    public string StatusText => Success ? "成功" : "失败";

    public string PartText => PartCount <= 1 ? "1/1" : $"{PartIndex}/{PartCount}";

    public string AttemptText => string.IsNullOrWhiteSpace(AttemptId)
        ? "历史批次"
        : (IsLatestAttempt ? $"最近批次 {AttemptId}" : $"批次 {AttemptId}");
}

public enum MeetingDeliveryStatus
{
    NotSent,
    Succeeded,
    Failed
}

public enum MeetingAudioFileStatus
{
    Unknown,
    Available,
    Missing,
    PossiblySilent
}

public enum MeetingAudioStatus
{
    NoAudio,
    Available,
    Missing,
    PossiblySilent
}
