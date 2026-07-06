using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Meetings;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class MinutesGeneratorTests
{
    [Fact]
    public async Task GenerateAsync_Uses_NewEnergy_Template()
    {
        var generator = new NewEnergyMinutesGenerator();
        var session = CreateSession();
        var transcript = new Transcript();

        var minutes = await generator.GenerateAsync(session, transcript);

        Assert.Contains("技术问题清单", minutes.Markdown);
        Assert.Contains("待办清单", minutes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_Renders_Custom_Template_When_Llm_Is_Not_Configured()
    {
        var generator = new NewEnergyMinutesGenerator(options: new LlmOptions
        {
            MinutesTemplate = new MinutesTemplateOptions
            {
                Markdown = """
                # {{Title}}
                类型：{{MeetingType}}
                内容：
                {{Transcript}}
                """
            }
        });
        var transcript = new Transcript
        {
            Segments =
            [
                new TranscriptSegment(TimeSpan.Zero, TimeSpan.FromSeconds(4), "张三", "确认下周完成并网方案。")
            ]
        };

        var minutes = await generator.GenerateAsync(CreateSession(), transcript);

        Assert.Contains("# 光伏项目技术方案讨论", minutes.Markdown);
        Assert.Contains("类型：技术方案讨论会", minutes.Markdown);
        Assert.Contains("确认下周完成并网方案", minutes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_Sends_Template_And_Custom_Prompt_To_Llm()
    {
        var provider = new CapturingLlmProvider();
        var generator = new NewEnergyMinutesGenerator(provider, new LlmOptions
        {
            MinutesTemplate = new MinutesTemplateOptions { Name = "concise" },
            CustomPrompt = "请额外输出风险等级。"
        });
        var transcript = new Transcript
        {
            Segments =
            [
                new TranscriptSegment(TimeSpan.Zero, TimeSpan.FromSeconds(4), "李四", "本周完成设计评审。")
            ]
        };

        await generator.GenerateAsync(CreateSession(), transcript);

        var userPrompt = Assert.Single(provider.Messages.Where(item => item.Role == "user")).Content;
        Assert.Contains("会议基本信息", userPrompt);
        Assert.Contains("请额外输出风险等级", userPrompt);
        Assert.Contains("本周完成设计评审", userPrompt);
    }

    private static MeetingSession CreateSession() =>
        new()
        {
            Id = "test",
            Title = "光伏项目技术方案讨论",
            MeetingType = "技术方案讨论会",
            StartedAt = DateTimeOffset.Parse("2026-07-02T10:00:00+08:00")
        };

    private sealed class CapturingLlmProvider : ILLMProvider
    {
        public IReadOnlyList<ChatMessage> Messages { get; private set; } = [];

        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            Messages = messages;
            return Task.FromResult("# 模型生成纪要");
        }
    }
}
