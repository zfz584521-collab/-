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

    [Fact]
    public async Task GenerateAsync_Replaces_Transcript_Placeholder_Returned_By_Llm()
    {
        var provider = new CapturingLlmProvider
        {
            Response = """
            # {{Title}}

            ## 全量转写

            {{Transcript}}
            """
        };
        var generator = new NewEnergyMinutesGenerator(provider);
        var transcript = new Transcript
        {
            Segments =
            [
                new TranscriptSegment(TimeSpan.Zero, TimeSpan.FromSeconds(4), "Speaker 1", "确认下周完成并网方案。")
            ]
        };

        var minutes = await generator.GenerateAsync(CreateSession(), transcript);

        Assert.DoesNotContain("{{Transcript}}", minutes.Markdown);
        Assert.Contains("[00:00:00-00:00:04] Speaker 1: 确认下周完成并网方案。", minutes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_Appends_Full_Transcript_When_Llm_Omits_It()
    {
        var provider = new CapturingLlmProvider
        {
            Response = "# 会议纪要\n\n## 一页摘要\n\n已整理。"
        };
        var generator = new NewEnergyMinutesGenerator(provider);
        var transcript = new Transcript
        {
            Segments =
            [
                new TranscriptSegment(TimeSpan.Zero, TimeSpan.FromSeconds(4), "Speaker 1", "这里是完整转写内容。")
            ]
        };

        var minutes = await generator.GenerateAsync(CreateSession(), transcript);

        Assert.Contains("## 全量转写", minutes.Markdown);
        Assert.Contains("[00:00:00-00:00:04] Speaker 1: 这里是完整转写内容。", minutes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_Removes_Llm_Preamble_And_Duplicate_Title()
    {
        var provider = new CapturingLlmProvider
        {
            Response = """
            好的，这是根据您提供的会议转写内容生成的会议纪要。

            # 光伏项目技术方案讨论会议纪要

            ## 会议基本信息

            - 会议类型：技术方案讨论会
            """
        };
        var generator = new NewEnergyMinutesGenerator(provider);
        var transcript = new Transcript
        {
            Segments =
            [
                new TranscriptSegment(TimeSpan.Zero, TimeSpan.FromSeconds(4), "Speaker 1", "这里是完整转写内容。")
            ]
        };

        var minutes = await generator.GenerateAsync(CreateSession(), transcript);

        Assert.DoesNotContain("好的，这是根据您提供的会议转写内容生成的会议纪要", minutes.Markdown);
        Assert.DoesNotContain("# 光伏项目技术方案讨论会议纪要", minutes.Markdown);
        Assert.StartsWith("## 会议基本信息", minutes.Markdown);
    }

    [Fact]
    public async Task GenerateAsync_Splits_Long_Transcript_Segments_Into_Readable_SubSegments()
    {
        var generator = new NewEnergyMinutesGenerator();
        var longText = string.Concat(Enumerable.Repeat(
            "第一句内容用于模拟较长的两分钟转写。第二句继续说明会议讨论内容。第三句补充行动项和背景信息。",
            8));
        var transcript = new Transcript
        {
            Segments =
            [
                new TranscriptSegment(TimeSpan.Zero, TimeSpan.FromMinutes(2), "system", longText)
            ]
        };

        var minutes = await generator.GenerateAsync(CreateSession(), transcript);

        Assert.Contains("[00:00:00-", minutes.Markdown);
        Assert.Contains("[00:00:", minutes.Markdown);
        Assert.Contains("-00:02:00] system:", minutes.Markdown);
        Assert.True(minutes.Markdown.Split("] system:").Length > 3);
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
        public string Response { get; init; } = "# 模型生成纪要";

        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        {
            Messages = messages;
            if (Response is not null)
            {
                return Task.FromResult(Response);
            }
            return Task.FromResult("# 模型生成纪要");
        }
    }
}
