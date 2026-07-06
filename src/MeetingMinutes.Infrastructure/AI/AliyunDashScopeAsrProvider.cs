using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class AliyunDashScopeAsrProvider : IASRProvider
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private const int MaxPollCount = 90;

    private readonly HttpClient _httpClient;
    private readonly AsrOptions _options;

    public AliyunDashScopeAsrProvider(HttpClient httpClient, AsrOptions options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public async Task<Transcript> TranscribeAsync(IReadOnlyList<string> audioFiles, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        var transcript = new Transcript();
        foreach (var audioFile in audioFiles.Where(File.Exists))
        {
            var audioUrl = AsrUrlTemplate.Resolve(_options.AudioFileUrlTemplate, audioFile);
            var taskId = await SubmitTaskAsync(audioUrl, cancellationToken);
            var transcriptionUrl = await WaitForTranscriptionUrlAsync(taskId, cancellationToken);
            var partial = await DownloadTranscriptAsync(transcriptionUrl, Path.GetFileNameWithoutExtension(audioFile), cancellationToken);
            transcript.Segments.AddRange(partial.Segments);
        }

        if (transcript.Segments.Count == 0)
        {
            transcript.Segments.Add(new TranscriptSegment(TimeSpan.Zero, TimeSpan.Zero, "ASR", "未找到可转写的音频文件。"));
        }

        return transcript;
    }

    private async Task<string> SubmitTaskAsync(string audioUrl, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, BuildSubmitUrl());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        request.Headers.Add("X-DashScope-Async", "enable");
        request.Content = JsonContent.Create(new
        {
            model = string.IsNullOrWhiteSpace(_options.Model) ? "paraformer-v2" : _options.Model,
            input = new
            {
                file_urls = new[] { audioUrl }
            },
            parameters = new
            {
                channel_id = new[] { 0 },
                language_hints = new[] { "zh", "en" }
            }
        });

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(responseText);
        var taskId = GetString(document.RootElement, "output", "task_id");
        if (string.IsNullOrWhiteSpace(taskId))
        {
            throw new InvalidOperationException("阿里云 ASR 未返回 task_id。");
        }

        return taskId;
    }

    private async Task<string> WaitForTranscriptionUrlAsync(string taskId, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxPollCount; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, BuildQueryUrl(taskId));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            response.EnsureSuccessStatusCode();

            using var document = JsonDocument.Parse(responseText);
            var root = document.RootElement;
            var status = GetString(root, "output", "task_status");
            if (status.Equals("SUCCEEDED", StringComparison.OrdinalIgnoreCase))
            {
                return GetSucceededTranscriptionUrl(root);
            }

            if (status.Equals("FAILED", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("CANCELED", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"阿里云 ASR 任务失败：{ExtractAliyunFailure(root)}");
            }

            await Task.Delay(PollInterval, cancellationToken);
        }

        throw new TimeoutException("阿里云 ASR 任务查询超时。");
    }

    private async Task<Transcript> DownloadTranscriptAsync(string transcriptionUrl, string speaker, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(transcriptionUrl, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        return ParseTranscriptJson(responseText, speaker);
    }

    public static Transcript ParseTranscriptJson(string responseText, string speaker)
    {
        using var document = JsonDocument.Parse(responseText);
        var transcript = new Transcript();
        if (document.RootElement.TryGetProperty("transcripts", out var transcripts) &&
            transcripts.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in transcripts.EnumerateArray())
            {
                if (item.TryGetProperty("sentences", out var sentences) &&
                    sentences.ValueKind == JsonValueKind.Array)
                {
                    foreach (var sentence in sentences.EnumerateArray())
                    {
                        var text = GetString(sentence, "text");
                        if (string.IsNullOrWhiteSpace(text))
                        {
                            continue;
                        }

                        transcript.Segments.Add(new TranscriptSegment(
                            TimeSpan.FromMilliseconds(GetDouble(sentence, "begin_time")),
                            TimeSpan.FromMilliseconds(GetDouble(sentence, "end_time")),
                            GetSpeaker(sentence, speaker),
                            text.Trim()));
                    }
                }

                if (transcript.Segments.Count == 0)
                {
                    var text = GetString(item, "text");
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        transcript.Segments.Add(new TranscriptSegment(TimeSpan.Zero, TimeSpan.Zero, speaker, text.Trim()));
                    }
                }
            }
        }

        return transcript;
    }

    private string BuildSubmitUrl() =>
        string.IsNullOrWhiteSpace(_options.Endpoint)
            ? "https://dashscope.aliyuncs.com/api/v1/services/audio/asr/transcription"
            : _options.Endpoint;

    private string BuildQueryUrl(string taskId)
    {
        if (!string.IsNullOrWhiteSpace(_options.QueryEndpoint))
        {
            return _options.QueryEndpoint.Replace("{taskId}", Uri.EscapeDataString(taskId), StringComparison.OrdinalIgnoreCase);
        }

        var submit = BuildSubmitUrl();
        var marker = "/api/v1/services/";
        var index = submit.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        var origin = index >= 0 ? submit[..index] : submit.TrimEnd('/');
        return $"{origin}/api/v1/tasks/{Uri.EscapeDataString(taskId)}";
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("阿里云 ASR ApiKey 为空。");
        }

        if (string.IsNullOrWhiteSpace(_options.AudioFileUrlTemplate))
        {
            throw new InvalidOperationException("阿里云录音文件识别需要公网音频 URL，请配置 AudioFileUrlTemplate。");
        }
    }

    private static string GetSucceededTranscriptionUrl(JsonElement root)
    {
        if (!root.TryGetProperty("output", out var output) ||
            !output.TryGetProperty("results", out var results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("阿里云 ASR 查询结果缺少 results。");
        }

        foreach (var result in results.EnumerateArray())
        {
            var status = GetString(result, "subtask_status");
            if (!status.Equals("SUCCEEDED", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var transcriptionUrl = GetString(result, "transcription_url");
            if (!string.IsNullOrWhiteSpace(transcriptionUrl))
            {
                return transcriptionUrl;
            }
        }

        throw new InvalidOperationException($"阿里云 ASR 没有成功的子任务：{ExtractAliyunFailure(root)}");
    }

    private static string ExtractAliyunFailure(JsonElement root)
    {
        if (root.TryGetProperty("output", out var output) &&
            output.TryGetProperty("results", out var results) &&
            results.ValueKind == JsonValueKind.Array)
        {
            var errors = results.EnumerateArray()
                .Select(item => $"{GetString(item, "code")} {GetString(item, "message")}".Trim())
                .Where(item => item.Length > 0)
                .ToList();
            if (errors.Count > 0)
            {
                return string.Join("; ", errors);
            }
        }

        return GetString(root, "message");
    }

    private static string GetSpeaker(JsonElement element, string fallback)
    {
        if (element.TryGetProperty("speaker_id", out var speaker) &&
            speaker.ValueKind == JsonValueKind.Number &&
            speaker.TryGetInt32(out var value))
        {
            return $"Speaker {value + 1}";
        }

        return fallback;
    }

    private static string GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? ""
            : "";

    private static string GetString(JsonElement element, string parentName, string propertyName) =>
        element.TryGetProperty(parentName, out var parent) ? GetString(parent, propertyName) : "";

    private static double GetDouble(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return 0;
        }

        return property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var value) ? value : 0;
    }
}
