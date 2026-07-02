using System.Text;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Core.AI;

public sealed class NewEnergyMinutesGenerator : IMinutesGenerator
{
    private readonly ILLMProvider? _llmProvider;

    public NewEnergyMinutesGenerator(ILLMProvider? llmProvider = null)
    {
        _llmProvider = llmProvider;
    }

    public async Task<MinutesDocument> GenerateAsync(
        MeetingSession session,
        Transcript transcript,
        CancellationToken cancellationToken = default)
    {
        var transcriptText = BuildTranscriptText(transcript);

        if (_llmProvider is not null && transcript.Segments.Count > 0)
        {
            var prompt = BuildPrompt(session, transcriptText);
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
            Markdown = BuildFallbackMinutes(session, transcriptText)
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

    private static string BuildPrompt(MeetingSession session, string transcriptText) =>
        $$"""
        请根据以下会议转写内容生成新能源工程会议纪要。

        会议标题：{{session.Title}}
        会议类型：{{session.MeetingType}}
        开始时间：{{session.StartedAt:yyyy-MM-dd HH:mm:ss}}

        输出结构必须包含：
        1. 会议基本信息
        2. 一页摘要
        3. 议题纪要
        4. 决议清单
        5. 待办清单
        6. 技术问题清单
        7. 风险与待确认项
        8. 全量转写
        9. 附件索引

        转写内容：
        {{transcriptText}}
        """;

    private static string BuildFallbackMinutes(MeetingSession session, string transcriptText) =>
        $$"""
        # {{session.Title}}会议纪要

        ## 会议基本信息

        - 会议类型：{{session.MeetingType}}
        - 开始时间：{{session.StartedAt:yyyy-MM-dd HH:mm:ss}}
        - 结束时间：{{session.EndedAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "未结束"}}

        ## 一页摘要

        待接入 ASR 和大模型后自动生成。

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

        {{(string.IsNullOrWhiteSpace(transcriptText) ? "暂无转写内容。" : transcriptText)}}

        ## 附件索引

        - 录音文件：见会议目录 `audio/`
        - 元数据：`metadata.json`
        """;
}

