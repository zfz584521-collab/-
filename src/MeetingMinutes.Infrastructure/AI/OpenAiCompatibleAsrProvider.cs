using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Meetings;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class OpenAiCompatibleAsrProvider : IASRProvider
{
    private static readonly TimeSpan MaxChunkDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MiMoMaxChunkDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MinChunkingDuration = TimeSpan.FromMinutes(5);
    private const int AsrSampleRate = 16000;
    private const int AsrChannels = 1;
    private const int AsrBitsPerSample = 16;
    private const int AsrBytesPerSecond = AsrSampleRate * AsrChannels * (AsrBitsPerSample / 8);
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
            foreach (var chunk in CreateTranscriptionInputs(audioFile))
            {
                try
                {
                    var partial = await TranscribeFileAsync(chunk.Path, chunk.SourcePath, cancellationToken);
                    transcript.Segments.AddRange(OffsetSegments(partial, chunk.Offset));
                }
                finally
                {
                    if (chunk.DeleteAfterUse)
                    {
                        TryDelete(chunk.Path);
                    }
                }
            }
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

    private async Task<Transcript> TranscribeFileAsync(string audioFile, string sourceAudioFile, CancellationToken cancellationToken)
    {
        return IsMiMoChatAsr()
            ? await TranscribeFileWithChatCompletionsAsync(audioFile, sourceAudioFile, cancellationToken)
            : await TranscribeFileWithMultipartAsync(audioFile, sourceAudioFile, cancellationToken);
    }

    private async Task<Transcript> TranscribeFileWithMultipartAsync(string audioFile, string sourceAudioFile, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, BuildTranscriptionUrl());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

        await using var stream = File.OpenRead(audioFile);
        using var content = new MultipartFormDataContent();
        using var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(GetContentType(sourceAudioFile));
        content.Add(fileContent, "file", Path.GetFileName(sourceAudioFile));
        content.Add(new StringContent(_options.Model), "model");
        content.Add(new StringContent("verbose_json"), "response_format");
        request.Content = content;

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccessStatusCode(response, responseText);

        return ParseTranscript(responseText, audioFile, sourceAudioFile);
    }

    private async Task<Transcript> TranscribeFileWithChatCompletionsAsync(
        string audioFile,
        string sourceAudioFile,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, BuildChatCompletionsUrl());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

        var audioBase64 = Convert.ToBase64String(await File.ReadAllBytesAsync(audioFile, cancellationToken));
        var body = new
        {
            model = _options.Model,
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new
                        {
                            type = "input_audio",
                            input_audio = new
                            {
                                data = audioBase64,
                                format = GetAudioFormat(sourceAudioFile)
                            }
                        }
                    }
                }
            },
            max_tokens = 4096
        };

        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSuccessStatusCode(response, responseText);

        return ParseChatCompletionTranscript(responseText, audioFile, sourceAudioFile);
    }

    private IReadOnlyList<TranscriptionInput> CreateTranscriptionInputs(string audioFile)
    {
        if (!Path.GetExtension(audioFile).Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return [new TranscriptionInput(audioFile, audioFile, TimeSpan.Zero, false)];
        }

        if (IsMiMoChatAsr())
        {
            return BuildNormalizedWavChunks(audioFile, MiMoMaxChunkDuration);
        }

        try
        {
            using var reader = new WaveFileReader(audioFile);
            if (reader.TotalTime <= MinChunkingDuration)
            {
                return [new TranscriptionInput(audioFile, audioFile, TimeSpan.Zero, false)];
            }
        }
        catch
        {
            return [new TranscriptionInput(audioFile, audioFile, TimeSpan.Zero, false)];
        }

        return BuildNormalizedWavChunks(audioFile, MaxChunkDuration);
    }

    private static IReadOnlyList<TranscriptionInput> BuildNormalizedWavChunks(string audioFile, TimeSpan maxChunkDuration)
    {
        var chunks = new List<TranscriptionInput>();
        try
        {
            using var reader = new WaveFileReader(audioFile);
            var sampleProvider = reader.ToSampleProvider();
            if (sampleProvider.WaveFormat.Channels > 1)
            {
                sampleProvider = new StereoToMonoSampleProvider(sampleProvider)
                {
                    LeftVolume = 0.5f,
                    RightVolume = 0.5f
                };
            }

            if (sampleProvider.WaveFormat.SampleRate != AsrSampleRate)
            {
                sampleProvider = new WdlResamplingSampleProvider(sampleProvider, AsrSampleRate);
            }

            var waveProvider = new SampleToWaveProvider16(sampleProvider);
            var targetFormat = new WaveFormat(AsrSampleRate, AsrBitsPerSample, AsrChannels);
            var bytesPerChunk = AsrBytesPerSecond * (int)maxChunkDuration.TotalSeconds;
            var buffer = new byte[Math.Min(bytesPerChunk, 1024 * 1024)];
            var chunkIndex = 0;
            var totalBytesWritten = 0L;

            while (true)
            {
                var chunkPath = Path.Combine(
                    Path.GetTempPath(),
                    $"{Path.GetFileNameWithoutExtension(audioFile)}-{Guid.NewGuid():N}-{++chunkIndex:00}.wav");
                var chunkBytesWritten = 0L;
                using (var writer = new WaveFileWriter(chunkPath, targetFormat))
                {
                    while (chunkBytesWritten < bytesPerChunk)
                    {
                        var bytesToRead = (int)Math.Min(buffer.Length, bytesPerChunk - chunkBytesWritten);
                        var bytesRead = waveProvider.Read(buffer, 0, bytesToRead);
                        if (bytesRead <= 0)
                        {
                            break;
                        }

                        writer.Write(buffer, 0, bytesRead);
                        chunkBytesWritten += bytesRead;
                        totalBytesWritten += bytesRead;
                    }
                }

                if (chunkBytesWritten <= 0)
                {
                    TryDelete(chunkPath);
                    break;
                }

                var offset = TimeSpan.FromSeconds((double)(totalBytesWritten - chunkBytesWritten) / AsrBytesPerSecond);
                chunks.Add(new TranscriptionInput(chunkPath, audioFile, offset, true));
                if (chunkBytesWritten < bytesPerChunk)
                {
                    break;
                }
            }
        }
        catch
        {
            foreach (var chunk in chunks)
            {
                TryDelete(chunk.Path);
            }

            return [new TranscriptionInput(audioFile, audioFile, TimeSpan.Zero, false)];
        }

        return chunks.Count == 0
            ? [new TranscriptionInput(audioFile, audioFile, TimeSpan.Zero, false)]
            : chunks;
    }

    private static IEnumerable<TranscriptSegment> OffsetSegments(Transcript transcript, TimeSpan offset)
    {
        foreach (var segment in transcript.Segments)
        {
            yield return segment with
            {
                Start = segment.Start + offset,
                End = segment.End + offset
            };
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Temporary ASR chunks are best-effort cleanup.
        }
    }

    private Transcript ParseTranscript(string responseText, string audioFile, string sourceAudioFile)
    {
        using var document = JsonDocument.Parse(responseText);
        var root = document.RootElement;
        var transcript = new Transcript();
        var speaker = Path.GetFileNameWithoutExtension(sourceAudioFile);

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
                    TimeSpan.FromSeconds(GetTimestampSeconds(segment, "start", "begin_time", "start_time")),
                    TimeSpan.FromSeconds(GetTimestampSeconds(segment, "end", "end_time", "stop_time")),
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

        return EnsureUsableTimestamps(transcript, GetAudioDuration(audioFile));
    }

    private Transcript ParseChatCompletionTranscript(string responseText, string audioFile, string sourceAudioFile)
    {
        using var document = JsonDocument.Parse(responseText);
        var root = document.RootElement;
        var transcript = new Transcript();
        var speaker = Path.GetFileNameWithoutExtension(sourceAudioFile);
        var text = "";

        if (root.TryGetProperty("choices", out var choices) &&
            choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0)
        {
            var message = choices[0].GetProperty("message");
            text = GetString(message, "content");
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            transcript.Segments.Add(new TranscriptSegment(
                TimeSpan.Zero,
                TimeSpan.Zero,
                speaker,
                text.Trim()));
        }

        return EnsureUsableTimestamps(transcript, GetAudioDuration(audioFile));
    }

    private static Transcript EnsureUsableTimestamps(Transcript transcript, TimeSpan audioDuration)
    {
        if (transcript.Segments.Count == 0 ||
            transcript.Segments.Any(segment => segment.End > segment.Start))
        {
            return transcript;
        }

        var totalSeconds = audioDuration > TimeSpan.Zero
            ? audioDuration.TotalSeconds
            : transcript.Segments.Sum(segment => EstimateSegmentSeconds(segment.Text));
        totalSeconds = Math.Max(totalSeconds, transcript.Segments.Count);

        var totalWeight = transcript.Segments.Sum(segment => Math.Max(1, segment.Text.Length));
        var cursor = TimeSpan.Zero;
        var normalized = new Transcript();
        for (var index = 0; index < transcript.Segments.Count; index++)
        {
            var segment = transcript.Segments[index];
            var isLast = index == transcript.Segments.Count - 1;
            var segmentSeconds = isLast
                ? Math.Max(0.1, totalSeconds - cursor.TotalSeconds)
                : Math.Max(0.1, totalSeconds * Math.Max(1, segment.Text.Length) / totalWeight);
            var end = isLast
                ? TimeSpan.FromSeconds(totalSeconds)
                : cursor + TimeSpan.FromSeconds(segmentSeconds);

            normalized.Segments.Add(segment with
            {
                Start = cursor,
                End = end
            });
            cursor = end;
        }

        return normalized;
    }

    private static double EstimateSegmentSeconds(string text) =>
        Math.Max(5, Math.Ceiling((text?.Length ?? 0) / 7.0));

    private static TimeSpan GetAudioDuration(string audioFile)
    {
        if (!Path.GetExtension(audioFile).Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return TimeSpan.Zero;
        }

        try
        {
            using var reader = new WaveFileReader(audioFile);
            return reader.TotalTime;
        }
        catch
        {
            return TimeSpan.Zero;
        }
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

    private string BuildChatCompletionsUrl()
    {
        var endpoint = _options.Endpoint!.TrimEnd('/');
        if (endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            return endpoint;
        }

        return endpoint.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{endpoint}/chat/completions"
            : $"{endpoint}/v1/chat/completions";
    }

    private bool IsMiMoChatAsr() =>
        (_options.Model?.Equals("mimo-v2.5-asr", StringComparison.OrdinalIgnoreCase) == true) ||
        ((_options.Endpoint?.Contains("xiaomimimo.com", StringComparison.OrdinalIgnoreCase) == true) &&
         (_options.Model?.Contains("asr", StringComparison.OrdinalIgnoreCase) == true));

    private static void EnsureSuccessStatusCode(HttpResponseMessage response, string responseText)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var message = string.IsNullOrWhiteSpace(responseText)
            ? $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase})."
            : $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). {responseText}";
        throw new HttpRequestException(message, null, response.StatusCode);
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

    private static string GetAudioFormat(string audioFile) =>
        Path.GetExtension(audioFile).ToLowerInvariant() switch
        {
            ".mp3" => "mp3",
            ".m4a" => "m4a",
            ".wav" => "wav",
            ".webm" => "webm",
            _ => "wav"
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

    private static double GetTimestampSeconds(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var value = GetDouble(element, propertyName);
            if (value > 0)
            {
                return value > 10_000 ? value / 1000 : value;
            }
        }

        return 0;
    }

    private sealed record TranscriptionInput(string Path, string SourcePath, TimeSpan Offset, bool DeleteAfterUse);
}
