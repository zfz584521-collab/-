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

    [Fact]
    public void LlmOptions_Defaults_Use_NewEnergy_Template()
    {
        var options = new LlmOptions();

        Assert.Equal("new-energy-project", options.MinutesTemplate.Name);
        Assert.Null(options.MinutesTemplate.Markdown);
        Assert.Null(options.CustomPrompt);
    }
}
