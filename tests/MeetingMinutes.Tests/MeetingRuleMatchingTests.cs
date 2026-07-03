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
    public void MatchesTitle_DoesNotMatch_DingTalkHomeTitle()
    {
        var rule = new MeetingAppRule
        {
            Name = "钉钉会议",
            WindowTitleKeywords = ["会议"],
            ExcludedWindowTitles = ["钉钉"]
        };

        Assert.False(WindowsProcessMeetingDetector.MatchesTitleForTest(rule, "钉钉"));
    }

    [Fact]
    public void MatchesTitle_Matches_DingTalkMeetingWindowTitle()
    {
        var rule = new MeetingAppRule
        {
            Name = "钉钉会议",
            WindowTitleKeywords = ["钉钉会议"],
            ExcludedWindowTitles = ["钉钉"]
        };

        Assert.True(WindowsProcessMeetingDetector.MatchesTitleForTest(rule, "钉钉会议"));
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
