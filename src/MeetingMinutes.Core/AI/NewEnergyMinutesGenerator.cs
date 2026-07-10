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
            markdown = FinalizeGeneratedMarkdown(session, markdown, transcriptText);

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
            foreach (var part in SplitTranscriptSegment(item))
            {
                builder.AppendLine($"[{part.Start:hh\\:mm\\:ss}-{part.End:hh\\:mm\\:ss}] {item.Speaker}: {part.Text}");
            }
        }

        return builder.ToString();
    }

    private static IReadOnlyList<(TimeSpan Start, TimeSpan End, string Text)> SplitTranscriptSegment(TranscriptSegment segment)
    {
        var text = NormalizeTranscriptText(segment.Text);
        if (text.Length <= 220)
        {
            return [(segment.Start, segment.End, text)];
        }

        var chunks = SplitTextBySentence(text, maxCharacters: 180);
        if (chunks.Count <= 1)
        {
            return [(segment.Start, segment.End, text)];
        }

        var duration = segment.End - segment.Start;
        if (duration <= TimeSpan.Zero)
        {
            return chunks.Select(item => (segment.Start, segment.End, item)).ToList();
        }

        var totalCharacters = Math.Max(1, chunks.Sum(item => item.Length));
        var result = new List<(TimeSpan Start, TimeSpan End, string Text)>();
        var consumedCharacters = 0;
        for (var index = 0; index < chunks.Count; index++)
        {
            var start = segment.Start + TimeSpan.FromTicks(duration.Ticks * consumedCharacters / totalCharacters);
            consumedCharacters += chunks[index].Length;
            var end = index == chunks.Count - 1
                ? segment.End
                : segment.Start + TimeSpan.FromTicks(duration.Ticks * consumedCharacters / totalCharacters);
            result.Add((start, end, chunks[index]));
        }

        return result;
    }

    private static List<string> SplitTextBySentence(string text, int maxCharacters)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();
        foreach (var sentence in EnumerateSentences(text))
        {
            if (current.Length > 0 && current.Length + sentence.Length > maxCharacters)
            {
                chunks.Add(current.ToString().Trim());
                current.Clear();
            }

            if (sentence.Length > maxCharacters)
            {
                if (current.Length > 0)
                {
                    chunks.Add(current.ToString().Trim());
                    current.Clear();
                }

                chunks.AddRange(SplitLongText(sentence, maxCharacters));
                continue;
            }

            current.Append(sentence);
        }

        if (current.Length > 0)
        {
            chunks.Add(current.ToString().Trim());
        }

        return chunks.Where(item => !string.IsNullOrWhiteSpace(item)).ToList();
    }

    private static IEnumerable<string> EnumerateSentences(string text)
    {
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (!IsSentenceBoundary(text[index]))
            {
                continue;
            }

            var length = index - start + 1;
            var sentence = text.Substring(start, length).Trim();
            if (!string.IsNullOrWhiteSpace(sentence))
            {
                yield return sentence;
            }

            start = index + 1;
        }

        if (start < text.Length)
        {
            var sentence = text[start..].Trim();
            if (!string.IsNullOrWhiteSpace(sentence))
            {
                yield return sentence;
            }
        }
    }

    private static IEnumerable<string> SplitLongText(string text, int maxCharacters)
    {
        for (var start = 0; start < text.Length; start += maxCharacters)
        {
            yield return text.Substring(start, Math.Min(maxCharacters, text.Length - start)).Trim();
        }
    }

    private static bool IsSentenceBoundary(char ch) =>
        ch is '。' or '！' or '？' or '；' or ';' or '!' or '?' or '\n';

    private static string NormalizeTranscriptText(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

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

    private static string FinalizeGeneratedMarkdown(MeetingSession session, string markdown, string transcriptText)
    {
        var transcriptBlock = string.IsNullOrWhiteSpace(transcriptText)
            ? "暂无转写内容。"
            : transcriptText.TrimEnd();

        var result = ApplyTemplateVariables(session, markdown)
            .Replace("{{Transcript}}", transcriptBlock);
        result = CleanGeneratedMarkdown(session, result);

        if (result.Contains(transcriptBlock, StringComparison.Ordinal))
        {
            return result;
        }

        return $"{result.TrimEnd()}{Environment.NewLine}{Environment.NewLine}## 全量转写{Environment.NewLine}{Environment.NewLine}{transcriptBlock}{Environment.NewLine}";
    }

    private static string CleanGeneratedMarkdown(MeetingSession session, string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n').ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
        {
            lines.RemoveAt(0);
        }

        while (lines.Count > 0 && IsLeadingAssistantIntro(lines[0]))
        {
            lines.RemoveAt(0);
            while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
            {
                lines.RemoveAt(0);
            }
        }

        if (lines.Count > 0 && IsDuplicateTitleHeading(lines[0], session))
        {
            lines.RemoveAt(0);
            while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
            {
                lines.RemoveAt(0);
            }
        }

        return string.Join('\n', lines).TrimEnd() + Environment.NewLine;
    }

    private static bool IsLeadingAssistantIntro(string line)
    {
        var trimmed = line.Trim();
        return !trimmed.StartsWith('#') &&
               trimmed.Length <= 120 &&
               (trimmed.StartsWith("好的", StringComparison.Ordinal) ||
                trimmed.StartsWith("以下是", StringComparison.Ordinal) ||
                trimmed.StartsWith("这是", StringComparison.Ordinal)) &&
               trimmed.Contains("会议纪要", StringComparison.Ordinal);
    }

    private static bool IsDuplicateTitleHeading(string line, MeetingSession session)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith("# ", StringComparison.Ordinal))
        {
            return false;
        }

        var heading = trimmed[2..].Trim();
        var expectedTitle = $"{session.Title}会议纪要";
        return heading.Equals(expectedTitle, StringComparison.Ordinal) ||
               heading.Equals(session.Title, StringComparison.Ordinal);
    }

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
