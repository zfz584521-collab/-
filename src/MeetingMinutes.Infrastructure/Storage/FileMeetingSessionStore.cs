using System.Text.Encodings.Web;
using System.Text.Json;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Infrastructure.Storage;

public sealed class FileMeetingSessionStore : IMeetingSessionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private const long PossiblySilentWavBytes = 1024;

    private readonly string _outputRoot;

    public FileMeetingSessionStore(string outputRoot)
    {
        _outputRoot = Path.GetFullPath(outputRoot);
    }

    public MeetingSession CreateSession(string meetingType, DateTimeOffset startedAt)
    {
        Directory.CreateDirectory(_outputRoot);
        var id = $"{startedAt:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..24];
        var directory = Path.Combine(_outputRoot, id);
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(directory, "audio"));

        var session = new MeetingSession
        {
            Id = id,
            Title = $"{meetingType}-{startedAt:yyyyMMdd-HHmm}",
            MeetingType = meetingType,
            StartedAt = startedAt,
            DirectoryPath = directory
        };

        SaveMetadata(session);
        return session;
    }

    public void SaveMetadata(MeetingSession session)
    {
        var path = Path.Combine(session.DirectoryPath, "metadata.json");
        var json = JsonSerializer.Serialize(session, JsonOptions);
        File.WriteAllText(path, json);
    }

    public string SaveMinutes(
        MeetingSession session,
        MinutesDocument minutes,
        MinutesExportFormat exportFormat = MinutesExportFormat.Word)
    {
        var path = Path.Combine(session.DirectoryPath, "minutes.md");
        File.WriteAllText(path, minutes.Markdown);
        var wordPath = Path.Combine(session.DirectoryPath, "minutes.docx");
        WordMinutesDocumentWriter.Write(
            wordPath,
            session,
            minutes);

        if (exportFormat == MinutesExportFormat.Pdf)
        {
            var pdfPath = Path.Combine(session.DirectoryPath, "minutes.pdf");
            PdfMinutesDocumentConverter.Convert(wordPath, pdfPath);
            return pdfPath;
        }

        return wordPath;
    }

    public IReadOnlyList<MeetingSessionSummary> ListRecentSessions(int count)
    {
        if (!Directory.Exists(_outputRoot))
        {
            return [];
        }

        return Directory.EnumerateDirectories(_outputRoot)
            .Select(TryLoadSessionFromDirectory)
            .Where(session => session is not null)
            .Select(session => session!)
            .OrderByDescending(session => session.StartedAt)
            .Take(Math.Max(0, count))
            .Select(CreateSummary)
            .ToList();
    }

    public MeetingSession? LoadSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !Directory.Exists(_outputRoot))
        {
            return null;
        }

        var directory = Path.Combine(_outputRoot, sessionId);
        return TryLoadSessionFromDirectory(directory);
    }

    public MinutesDocument? LoadMinutes(MeetingSession session)
    {
        var path = Path.Combine(session.DirectoryPath, "minutes.md");
        if (!File.Exists(path))
        {
            return null;
        }

        return new MinutesDocument
        {
            Title = $"{session.Title}会议纪要",
            Markdown = File.ReadAllText(path),
            GeneratedAt = File.GetLastWriteTime(path)
        };
    }

    public MeetingSessionDetails? LoadDetails(string sessionId)
    {
        var session = LoadSession(sessionId);
        if (session is null)
        {
            return null;
        }

        return new MeetingSessionDetails(
            CreateSummary(session),
            CreateAudioFileDetails(session),
            LoadDeliveryRecords(session.DirectoryPath));
    }

    private static MeetingSession? TryLoadSessionFromDirectory(string directory)
    {
        try
        {
            var path = Path.Combine(directory, "metadata.json");
            if (!File.Exists(path))
            {
                return null;
            }

            var session = JsonSerializer.Deserialize<MeetingSession>(File.ReadAllText(path), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            return session is null
                ? null
                : EnsureDirectoryPath(session, directory);
        }
        catch
        {
            return null;
        }
    }

    private static MeetingSession EnsureDirectoryPath(MeetingSession session, string directory)
    {
        if (!string.IsNullOrWhiteSpace(session.DirectoryPath) &&
            Path.IsPathRooted(session.DirectoryPath))
        {
            return session;
        }

        var resolvedDirectory = string.IsNullOrWhiteSpace(session.DirectoryPath)
            ? directory
            : Path.GetFullPath(session.DirectoryPath);

        return new MeetingSession
        {
            Id = session.Id,
            Title = session.Title,
            MeetingType = session.MeetingType,
            StartedAt = session.StartedAt,
            EndedAt = session.EndedAt,
            DirectoryPath = resolvedDirectory,
            AudioFiles = session.AudioFiles,
            Metadata = session.Metadata
        };
    }

    private static MeetingSessionSummary CreateSummary(MeetingSession session)
    {
        var delivery = GetDeliveryStatus(session.DirectoryPath);
        var audio = GetAudioStatus(session);
        return new MeetingSessionSummary(
            session.Id,
            session.Title,
            session.MeetingType,
            session.StartedAt,
            File.Exists(Path.Combine(session.DirectoryPath, "minutes.md")),
            session.DirectoryPath,
            delivery.Status,
            delivery.FailureReason,
            audio.Status,
            audio.FileCount,
            audio.MissingFileCount,
            audio.PossiblySilentFileCount);
    }

    private static DeliverySummary GetDeliveryStatus(string directory)
    {
        var path = Path.Combine(directory, "delivery.json");
        if (!File.Exists(path))
        {
            return new DeliverySummary(MeetingDeliveryStatus.NotSent, null);
        }

        try
        {
            var records = LoadDeliveryRecords(directory);
            if (records.Count == 0)
            {
                return new DeliverySummary(MeetingDeliveryStatus.NotSent, null);
            }

            var latestRecords = GetLatestAttemptRecords(records);
            var failedRecord = latestRecords.FirstOrDefault(item => !item.Success);

            if (failedRecord is not null)
            {
                return new DeliverySummary(MeetingDeliveryStatus.Failed, GetDeliveryFailureReason(failedRecord));
            }

            var hasSuccess = latestRecords.Any(item => item.Success);
            return hasSuccess
                ? new DeliverySummary(MeetingDeliveryStatus.Succeeded, null)
                : new DeliverySummary(MeetingDeliveryStatus.Failed, "delivery.json 最近批次未包含有效发送结果。");
        }
        catch (Exception ex)
        {
            return new DeliverySummary(MeetingDeliveryStatus.Failed, $"delivery.json 无法读取：{ex.Message}");
        }
    }

    private static string GetDeliveryFailureReason(MeetingDeliveryRecordDetail record)
    {
        if (!string.IsNullOrWhiteSpace(record.TargetName) && !string.IsNullOrWhiteSpace(record.Error))
        {
            return $"{record.TargetName}：{record.Error}";
        }

        return string.IsNullOrWhiteSpace(record.Error) ? "发送失败，未记录失败原因。" : record.Error;
    }

    private static AudioSummary GetAudioStatus(MeetingSession session)
    {
        if (session.AudioFiles.Count == 0)
        {
            return new AudioSummary(MeetingAudioStatus.NoAudio, 0, 0, 0);
        }

        var missing = 0;
        var possiblySilent = 0;
        foreach (var audioFile in session.AudioFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.IsPathRooted(audioFile)
                ? audioFile
                : Path.Combine(session.DirectoryPath, audioFile);
            if (!File.Exists(path))
            {
                missing++;
                continue;
            }

            if (new FileInfo(path).Length <= PossiblySilentWavBytes)
            {
                possiblySilent++;
            }
        }

        if (missing > 0)
        {
            return new AudioSummary(MeetingAudioStatus.Missing, session.AudioFiles.Count, missing, possiblySilent);
        }

        if (possiblySilent > 0)
        {
            return new AudioSummary(MeetingAudioStatus.PossiblySilent, session.AudioFiles.Count, missing, possiblySilent);
        }

        return new AudioSummary(MeetingAudioStatus.Available, session.AudioFiles.Count, missing, possiblySilent);
    }

    private static IReadOnlyList<MeetingAudioFileDetail> CreateAudioFileDetails(MeetingSession session)
    {
        return session.AudioFiles
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(audioFile =>
            {
                var path = ResolveAudioPath(session, audioFile);
                if (!File.Exists(path))
                {
                    return new MeetingAudioFileDetail(
                        path,
                        Path.GetFileName(path),
                        Exists: false,
                        SizeBytes: null,
                        MeetingAudioFileStatus.Missing);
                }

                var size = new FileInfo(path).Length;
                var status = size <= PossiblySilentWavBytes
                    ? MeetingAudioFileStatus.PossiblySilent
                    : MeetingAudioFileStatus.Available;
                return new MeetingAudioFileDetail(
                    path,
                    Path.GetFileName(path),
                    Exists: true,
                    SizeBytes: size,
                    status);
            })
            .ToList();
    }

    private static string ResolveAudioPath(MeetingSession session, string audioFile) =>
        Path.IsPathRooted(audioFile)
            ? audioFile
            : Path.Combine(session.DirectoryPath, audioFile);

    private static IReadOnlyList<MeetingDeliveryRecordDetail> LoadDeliveryRecords(string directory)
    {
        var path = Path.Combine(directory, "delivery.json");
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var records = document.RootElement
                .EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Object)
                .Select(ReadDeliveryRecord)
                .ToList();
            var latestAttemptId = GetLatestAttemptId(records);
            return records
                .Select(item => item with
                {
                    IsLatestAttempt = IsLatestAttempt(item, latestAttemptId)
                })
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static MeetingDeliveryRecordDetail ReadDeliveryRecord(JsonElement record)
    {
        return new MeetingDeliveryRecordDetail(
            GetString(record, "TargetName") ?? "未知目标",
            GetString(record, "Type") ?? "unknown",
            GetBoolean(record, "Success"),
            GetInt32(record, "PartIndex", 1),
            GetInt32(record, "PartCount", 1),
            GetString(record, "Error"),
            GetDateTimeOffset(record, "SentAt"),
            GetString(record, "AttemptId"),
            IsLatestAttempt: false);
    }

    private static IReadOnlyList<MeetingDeliveryRecordDetail> GetLatestAttemptRecords(
        IReadOnlyList<MeetingDeliveryRecordDetail> records)
    {
        var latestAttemptId = GetLatestAttemptId(records);
        return records
            .Where(item => IsLatestAttempt(item, latestAttemptId))
            .ToList();
    }

    private static string? GetLatestAttemptId(IReadOnlyList<MeetingDeliveryRecordDetail> records)
    {
        var latestWithAttempt = records
            .Where(item => !string.IsNullOrWhiteSpace(item.AttemptId))
            .OrderByDescending(item => item.SentAt ?? DateTimeOffset.MinValue)
            .FirstOrDefault();
        return latestWithAttempt?.AttemptId;
    }

    private static bool IsLatestAttempt(MeetingDeliveryRecordDetail record, string? latestAttemptId) =>
        string.IsNullOrWhiteSpace(latestAttemptId)
            ? string.IsNullOrWhiteSpace(record.AttemptId)
            : string.Equals(record.AttemptId, latestAttemptId, StringComparison.OrdinalIgnoreCase);

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool GetBoolean(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.True;

    private static int GetInt32(JsonElement element, string propertyName, int fallback)
    {
        return element.TryGetProperty(propertyName, out var value) && value.TryGetInt32(out var result)
            ? result
            : fallback;
    }

    private static DateTimeOffset? GetDateTimeOffset(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        if (value.TryGetDateTimeOffset(out var result))
        {
            return result;
        }

        return value.ValueKind == JsonValueKind.String &&
               DateTimeOffset.TryParse(value.GetString(), out result)
            ? result
            : null;
    }

    private sealed record DeliverySummary(MeetingDeliveryStatus Status, string? FailureReason);

    private sealed record AudioSummary(
        MeetingAudioStatus Status,
        int FileCount,
        int MissingFileCount,
        int PossiblySilentFileCount);
}
