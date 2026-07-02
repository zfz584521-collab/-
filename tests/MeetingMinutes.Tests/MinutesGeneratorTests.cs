using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Meetings;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class MinutesGeneratorTests
{
    [Fact]
    public async Task GenerateAsync_Uses_NewEnergy_Template()
    {
        var generator = new NewEnergyMinutesGenerator();
        var session = new MeetingSession
        {
            Id = "test",
            Title = "光伏项目技术方案讨论",
            MeetingType = "技术方案讨论会议",
            StartedAt = DateTimeOffset.Parse("2026-07-02T10:00:00+08:00")
        };
        var transcript = new Transcript();

        var minutes = await generator.GenerateAsync(session, transcript);

        Assert.Contains("技术问题清单", minutes.Markdown);
        Assert.Contains("待办清单", minutes.Markdown);
    }
}

