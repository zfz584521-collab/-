using System.Text;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Core.AI;

public sealed class NewEnergyMinutesGenerator : IMinutesGenerator
{
    private readonly ILLMProvider? _llmProvider;
    private readonly LlmOptions _options;

    public NewEnergyMinutesGenerator(ILLMProvider? llmProvider = null, LlmOptions? options = null)
    {
        _llmProvider = llmProvider;
        _options = options ?? new LlmOptions();
    }

    public async Task<MinutesDocument> GenerateAsync(
        MeetingSession session,
        Transcript transcript,
        CancellationToken cancellationToken = default)
    {
        var transcriptText = BuildTranscriptText(transcript);
        var template = ResolveTemplate(_options.MinutesTemplate);

        if (_llmProvider is not null && transcript.Segments.Count > 0)
        {
            var prompt = BuildPrompt(session, transcriptText, template, _options.CustomPrompt);
            var markdown = await _llmProvider.CompleteAsync(
                [new ChatMessage("system", "你是新能源工程项目会议纪要助手，输出严谨、结构化、可追责的中文会议纪要。"),
                 new ChatMessage("user", prompt)],
                cancellationToken);

            return new MinutesDocument
            {
                Title = $"{session.Title}会议纪要",
                Markdown = markdown
            };
        }

        return new MinutesDocument
        {
            Title = $"{session.Title}会议纪要",
            Markdown = BuildFallbackMinutes(session, transcriptText, template)
        };
    }

    private static string BuildTranscriptText(Transcript transcript)
    {
        var builder = new StringBuilder();
        foreach (var item in transcript.Segments)
        {
            builder.AppendLine($"[{item.Start:hh\\:mm\\:ss}-{item.End:hh\\:mm\\:ss}] {item.Speaker}: {item.Text}");
        }

        return builder.ToString();
    }

    private static string BuildPrompt(
        MeetingSession session,
        string transcriptText,
        string template,
        string? customPrompt) =>
        $$"""
        请根据以下会议转写内容生成会议纪要。
        会议标题：{{session.Title}}
        会议类型：{{session.MeetingType}}
        开始时间：{{session.StartedAt:yyyy-MM-dd HH:mm:ss}}

        请严格按以下 Markdown 模板生成，保留标题层级、表格结构，并将无法从转写中确认的信息标记为“待确认”。
        {{ApplyTemplateVariables(session, template)}}

        {{BuildCustomPromptBlock(customPrompt)}}

        转写内容：
        {{transcriptText}}
        """;

    private static string BuildFallbackMinutes(MeetingSession session, string transcriptText, string template) =>
        ApplyTemplateVariables(session, template)
            .Replace("{{Transcript}}", string.IsNullOrWhiteSpace(transcriptText) ? "暂无转写内容。" : transcriptText);

    private static string ResolveTemplate(MinutesTemplateOptions? options)
    {
        if (!string.IsNullOrWhiteSpace(options?.Markdown))
        {
            return options.Markdown;
        }

        return (options?.Name ?? "").Equals("concise", StringComparison.OrdinalIgnoreCase)
            ? ConciseTemplate
            : NewEnergyProjectTemplate;
    }

    private static string ApplyTemplateVariables(MeetingSession session, string template) =>
        template
            .Replace("{{Title}}", session.Title)
            .Replace("{{MeetingType}}", session.MeetingType)
            .Replace("{{StartedAt}}", session.StartedAt.ToString("yyyy-MM-dd HH:mm:ss"))
            .Replace("{{EndedAt}}", session.EndedAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "未结束");

    private static string BuildCustomPromptBlock(string? customPrompt) =>
        string.IsNullOrWhiteSpace(customPrompt)
            ? ""
            : $"自定义生成要求：{Environment.NewLine}{customPrompt.Trim()}";

    private const string NewEnergyProjectTemplate =
        """
        # {{Title}}会议纪要

        ## 会议基本信息

        - 会议类型：{{MeetingType}}
        - 开始时间：{{StartedAt}}
        - 结束时间：{{EndedAt}}

        ## 一页摘要

        待生成。

        ## 议题纪要

        待生成。

        ## 决议清单

        | 序号 | 决议事项 | 依据 | 影响范围 |
        | --- | --- | --- | --- |
        | 1 | 待整理 | 待整理 | 待整理 |

        ## 待办清单

        | 序号 | 事项 | 责任人 | 截止时间 | 交付物 | 状态 |
        | --- | --- | --- | --- | --- | --- |
        | 1 | 待整理 | 待确认 | 待确认 | 待确认 | 未开始 |

        ## 技术问题清单

        | 专业 | 图号/文件号 | 问题描述 | 处理意见 |
        | --- | --- | --- | --- |
        | 待确认 | 待确认 | 待整理 | 待确认 |

        ## 风险与待确认项

        - 待整理。

        ## 全量转写

        {{Transcript}}

        ## 附件索引

        - 录音文件：见会议目录 `audio/`
        - 元数据：`metadata.json`
        """;

    private const string ConciseTemplate =
        """
        # {{Title}}会议纪要

        ## 会议基本信息

        - 会议类型：{{MeetingType}}
        - 开始时间：{{StartedAt}}
        - 结束时间：{{EndedAt}}

        ## 一页摘要

        待生成。

        ## 决议清单

        - 待整理。

        ## 待办清单

        - 待整理。

        ## 全量转写

        {{Transcript}}
        """;
}
