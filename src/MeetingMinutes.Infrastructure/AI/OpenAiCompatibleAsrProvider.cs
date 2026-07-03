using System.Net.Http.Headers;
using System.Text.Json;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class OpenAiCompatibleAsrProvider : IASRProvider
{
    private readonly HttpClient _httpClient;
    private readonly AsrOptions _options;

    public OpenAiCompatibleAsrProvider(HttpClient httpClient, AsrOptions options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public async Task<Transcript> TranscribeAsync(IReadOnlyList<string> audioFiles, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Endpoint))
        {
            throw new InvalidOperationException("ASR Endpoint is empty.");
        }

        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("ASR ApiKey is empty.");
        }

        var transcript = new Transcript();
        foreach (var audioFile in audioFiles.Where(File.Exists))
        {
            var partial = await TranscribeFileAsync(audioFile, cancellationToken);
            transcript.Segments.AddRange(partial.Segments);
        }

        if (transcript.Segments.Count == 0)
        {
            transcript.Segments.Add(new TranscriptSegment(
                TimeSpan.Zero,
                TimeSpan.Zero,
                "ASR",
                "未找到可转写的音频文件。"));
        }

        return transcript;
    }

    private async Task<Transcript> TranscribeFileAsync(string audioFile, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, BuildTranscriptionUrl());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

        await using var stream = File.OpenRead(audioFile);
        using var content = new MultipartFormDataContent();
        using var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(GetContentType(audioFile));
        content.Add(fileContent, "file", Path.GetFileName(audioFile));
        content.Add(new StringContent(_options.Model), "model");
        content.Add(new StringContent("verbose_json"), "response_format");
        request.Content = content;

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();

        return ParseTranscript(responseText, audioFile);
    }

    private Transcript ParseTranscript(string responseText, string audioFile)
    {
        using var document = JsonDocument.Parse(responseText);
        var root = document.RootElement;
        var transcript = new Transcript();
        var speaker = Path.GetFileNameWithoutExtension(audioFile);

        if (root.TryGetProperty("segments", out var segments) && segments.ValueKind == JsonValueKind.Array)
        {
            foreach (var segment in segments.EnumerateArray())
            {
                var text = GetString(segment, "text");
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                transcript.Segments.Add(new TranscriptSegment(
                    TimeSpan.FromSeconds(GetDouble(segment, "start")),
                    TimeSpan.FromSeconds(GetDouble(segment, "end")),
                    speaker,
                    text.Trim()));
            }
        }

        if (transcript.Segments.Count == 0)
        {
            var text = GetString(root, "text");
            if (!string.IsNullOrWhiteSpace(text))
            {
                transcript.Segments.Add(new TranscriptSegment(
                    TimeSpan.Zero,
                    TimeSpan.Zero,
                    speaker,
                    text.Trim()));
            }
        }

        return transcript;
    }

    private string BuildTranscriptionUrl()
    {
        var endpoint = _options.Endpoint!.TrimEnd('/');
        return endpoint.EndsWith("/audio/transcriptions", StringComparison.OrdinalIgnoreCase)
            ? endpoint
            : endpoint.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                ? $"{endpoint}/audio/transcriptions"
                : $"{endpoint}/v1/audio/transcriptions";
    }

    private static string GetContentType(string audioFile) =>
        Path.GetExtension(audioFile).ToLowerInvariant() switch
        {
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".wav" => "audio/wav",
            ".webm" => "audio/webm",
            _ => "application/octet-stream"
        };

    private static string GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? ""
            : "";

    private static double GetDouble(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return 0;
        }

        return property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var value)
            ? value
            : 0;
    }
}
