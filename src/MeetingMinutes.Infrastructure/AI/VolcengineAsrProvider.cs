using System.Net.Http.Json;
using System.Text.Json;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class VolcengineAsrProvider : IASRProvider
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private const int MaxPollCount = 90;

    private readonly HttpClient _httpClient;
    private readonly AsrOptions _options;

    public VolcengineAsrProvider(HttpClient httpClient, AsrOptions options)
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
            var taskId = await SubmitTaskAsync(audioUrl, audioFile, cancellationToken);
            var partial = await WaitForResultAsync(taskId, Path.GetFileNameWithoutExtension(audioFile), cancellationToken);
            transcript.Segments.AddRange(partial.Segments);
        }

        if (transcript.Segments.Count == 0)
        {
            transcript.Segments.Add(new TranscriptSegment(TimeSpan.Zero, TimeSpan.Zero, "ASR", "未找到可转写的音频文件。"));
        }

        return transcript;
    }

    private async Task<string> SubmitTaskAsync(string audioUrl, string audioFile, CancellationToken cancellationToken)
    {
        var requestId = Guid.NewGuid().ToString("N");
        using var request = new HttpRequestMessage(HttpMethod.Post, BuildSubmitUrl());
        AddVolcengineHeaders(request, requestId);
        request.Content = JsonContent.Create(new
        {
            user = new
            {
                uid = Environment.UserName
            },
            audio = new
            {
                url = audioUrl,
                format = GetAudioFormat(audioFile)
            },
            request = new
            {
                model_name = string.IsNullOrWhiteSpace(_options.Model) ? "bigmodel" : _options.Model,
                enable_itn = true,
                enable_punc = true
            }
        });

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        EnsureVolcengineResponseSuccess(response, responseText);

        var taskId = ExtractTaskId(responseText);
        if (!string.IsNullOrWhiteSpace(taskId))
        {
            return taskId;
        }

        return response.Headers.TryGetValues("X-Api-Request-Id", out var values)
            ? values.FirstOrDefault() ?? requestId
            : requestId;
    }

    private async Task<Transcript> WaitForResultAsync(string taskId, string speaker, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxPollCount; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, BuildQueryUrl());
            AddVolcengineHeaders(request, taskId);

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            response.EnsureSuccessStatusCode();
            EnsureVolcengineResponseSuccess(response, responseText);

            var status = ExtractStatus(responseText);
            if (IsCompleted(status))
            {
                var transcript = ParseTranscriptJson(responseText, speaker);
                if (transcript.Segments.Count > 0)
                {
                    return transcript;
                }
            }

            if (IsFailed(status))
            {
                throw new InvalidOperationException($"火山引擎 ASR 任务失败：{ExtractMessage(responseText)}");
            }

            await Task.Delay(PollInterval, cancellationToken);
        }

        throw new TimeoutException("火山引擎 ASR 任务查询超时。");
    }

    public static Transcript ParseTranscriptJson(string responseText, string speaker)
    {
        using var document = JsonDocument.Parse(responseText);
        var transcript = new Transcript();
        var root = document.RootElement;

        AddUtteranceSegments(transcript, root, speaker);
        if (root.TryGetProperty("result", out var result))
        {
            AddUtteranceSegments(transcript, result, speaker);
            AddTextSegment(transcript, result, speaker);
        }

        AddTextSegment(transcript, root, speaker);
        return transcript;
    }

    private void AddVolcengineHeaders(HttpRequestMessage request, string requestId)
    {
        request.Headers.TryAddWithoutValidation("X-Api-App-Key", _options.AppId);
        request.Headers.TryAddWithoutValidation("X-Api-Access-Key", _options.ApiKey);
        request.Headers.TryAddWithoutValidation("X-Api-Resource-Id", ResolveResourceId());
        request.Headers.TryAddWithoutValidation("X-Api-Request-Id", requestId);
        request.Headers.TryAddWithoutValidation("X-Api-Sequence", "-1");
    }

    private string ResolveResourceId()
    {
        if (!string.IsNullOrWhiteSpace(_options.ResourceId))
        {
            return _options.ResourceId;
        }

        return _options.Model.Contains("2.0", StringComparison.OrdinalIgnoreCase) ||
               _options.Model.Contains("seed", StringComparison.OrdinalIgnoreCase)
            ? "volc.seedasr.auc"
            : "volc.bigasr.auc";
    }

    private string BuildSubmitUrl() =>
        string.IsNullOrWhiteSpace(_options.Endpoint)
            ? "https://openspeech.bytedance.com/api/v3/auc/bigmodel/submit"
            : _options.Endpoint;

    private string BuildQueryUrl()
    {
        if (!string.IsNullOrWhiteSpace(_options.QueryEndpoint))
        {
            return _options.QueryEndpoint;
        }

        var submit = BuildSubmitUrl();
        return submit.EndsWith("/submit", StringComparison.OrdinalIgnoreCase)
            ? submit[..^"/submit".Length] + "/query"
            : submit.TrimEnd('/') + "/query";
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.AppId))
        {
            throw new InvalidOperationException("火山引擎 ASR AppId 为空。");
        }

        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("火山引擎 ASR ApiKey/AccessKey 为空。");
        }

        if (string.IsNullOrWhiteSpace(_options.AudioFileUrlTemplate))
        {
            throw new InvalidOperationException("火山引擎录音文件识别需要公网音频 URL，请配置 AudioFileUrlTemplate。");
        }
    }

    private static void EnsureVolcengineResponseSuccess(HttpResponseMessage response, string responseText)
    {
        if (response.Headers.TryGetValues("X-Api-Status-Code", out var codes))
        {
            var code = codes.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(code) && code != "20000000")
            {
                var message = response.Headers.TryGetValues("X-Api-Message", out var messages)
                    ? messages.FirstOrDefault()
                    : ExtractMessage(responseText);
                throw new InvalidOperationException($"火山引擎 ASR 返回错误：{code} {message}");
            }
        }
    }

    private static void AddUtteranceSegments(Transcript transcript, JsonElement element, string speaker)
    {
        if (!element.TryGetProperty("utterances", out var utterances) || utterances.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var utterance in utterances.EnumerateArray())
        {
            var text = GetString(utterance, "text");
            if (string.IsNullOrWhiteSpace(text))
            {
                text = GetString(utterance, "utterance");
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            transcript.Segments.Add(new TranscriptSegment(
                TimeSpan.FromMilliseconds(GetDouble(utterance, "start_time")),
                TimeSpan.FromMilliseconds(GetDouble(utterance, "end_time")),
                GetSpeaker(utterance, speaker),
                text.Trim()));
        }
    }

    private static void AddTextSegment(Transcript transcript, JsonElement element, string speaker)
    {
        if (transcript.Segments.Count > 0)
        {
            return;
        }

        var text = GetString(element, "text");
        if (!string.IsNullOrWhiteSpace(text))
        {
            transcript.Segments.Add(new TranscriptSegment(TimeSpan.Zero, TimeSpan.Zero, speaker, text.Trim()));
        }
    }

    private static string? ExtractTaskId(string responseText)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            var root = document.RootElement;
            return GetString(root, "task_id") ??
                GetString(root, "id") ??
                (root.TryGetProperty("result", out var result) ? GetString(result, "task_id") : null);
        }
        catch
        {
            return null;
        }
    }

    private static string ExtractStatus(string responseText)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            var root = document.RootElement;
            return GetString(root, "status") ??
                GetString(root, "task_status") ??
                (root.TryGetProperty("result", out var result) ? GetString(result, "status") ?? GetString(result, "task_status") : "") ??
                "";
        }
        catch
        {
            return "";
        }
    }

    private static string ExtractMessage(string responseText)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            return GetString(document.RootElement, "message") ?? GetString(document.RootElement, "msg") ?? responseText;
        }
        catch
        {
            return responseText;
        }
    }

    private static bool IsCompleted(string status) =>
        string.IsNullOrWhiteSpace(status) ||
        status.Equals("done", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("success", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("succeeded", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("completed", StringComparison.OrdinalIgnoreCase);

    private static bool IsFailed(string status) =>
        status.Equals("failed", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("failure", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("error", StringComparison.OrdinalIgnoreCase);

    private static string GetAudioFormat(string audioFile)
    {
        var extension = Path.GetExtension(audioFile).TrimStart('.').ToLowerInvariant();
        return string.IsNullOrWhiteSpace(extension) ? "wav" : extension;
    }

    private static string GetSpeaker(JsonElement element, string fallback)
    {
        if (element.TryGetProperty("speaker_id", out var speakerId) &&
            speakerId.ValueKind == JsonValueKind.Number &&
            speakerId.TryGetInt32(out var value))
        {
            return $"Speaker {value + 1}";
        }

        return fallback;
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static double GetDouble(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return 0;
        }

        return property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var value) ? value : 0;
    }
}
