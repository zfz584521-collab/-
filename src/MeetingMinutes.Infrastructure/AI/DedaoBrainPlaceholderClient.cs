using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class DedaoBrainPlaceholderClient : IDedaoBrainClient
{
    public Task SyncAsync(MeetingSession session, MinutesDocument minutes, CancellationToken cancellationToken = default)
    {
        session.Metadata["DedaoBrain"] = "接口待确认，首版不执行真实同步。";
        return Task.CompletedTask;
    }
}

