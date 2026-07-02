using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Infrastructure.Detection;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class MeetingRuleMatchingTests
{
    [Fact]
    public void MatchesTitle_DoesNotMatch_ExcludedHomeTitle()
    {
        var rule = new MeetingAppRule
        {
            Name = "腾讯会议",
            WindowTitleKeywords = ["会议"],
            ExcludedWindowTitles = ["腾讯会议"]
        };

        Assert.False(WindowsProcessMeetingDetector.MatchesTitleForTest(rule, "腾讯会议"));
    }

    [Fact]
    public void MatchesTitle_Matches_QuickMeetingTitle()
    {
        var rule = new MeetingAppRule
        {
            Name = "腾讯会议",
            WindowTitleKeywords = ["会议"],
            ExcludedWindowTitles = ["腾讯会议"]
        };

        Assert.True(WindowsProcessMeetingDetector.MatchesTitleForTest(rule, "赵防震的快速会议"));
    }
}

