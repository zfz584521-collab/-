using MeetingMinutes.Core.Configuration;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void RecordingOptions_Defaults_DoNotAutoRecord()
    {
        var options = new RecordingOptions();

        Assert.False(options.AutoStartOnMeetingDetected);
        Assert.False(options.AutoStopOnMeetingEnded);
    }
}
