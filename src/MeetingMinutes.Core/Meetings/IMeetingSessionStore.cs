namespace MeetingMinutes.Core.Meetings;

public interface IMeetingSessionStore
{
    MeetingSession CreateSession(string meetingType, DateTimeOffset startedAt);
    void SaveMetadata(MeetingSession session);
    string SaveMinutes(MeetingSession session, MinutesDocument minutes);
}

