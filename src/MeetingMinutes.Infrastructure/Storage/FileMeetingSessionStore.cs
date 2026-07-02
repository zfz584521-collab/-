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

    private readonly string _outputRoot;

    public FileMeetingSessionStore(string outputRoot)
    {
        _outputRoot = outputRoot;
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

    public string SaveMinutes(MeetingSession session, MinutesDocument minutes)
    {
        var path = Path.Combine(session.DirectoryPath, "minutes.md");
        File.WriteAllText(path, minutes.Markdown);
        return path;
    }
}

