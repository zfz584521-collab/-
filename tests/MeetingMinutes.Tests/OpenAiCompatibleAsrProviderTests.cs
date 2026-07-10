using System.Net;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Infrastructure.AI;
using NAudio.Wave;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class OpenAiCompatibleAsrProviderTests
{
    [Fact]
    public async Task TranscribeAsync_SendsMultipartRequest_AndParsesSegments()
    {
        var handler = new CaptureHandler();
        using var httpClient = new HttpClient(handler);
        var provider = CreateProvider(httpClient);
        var audioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(audioPath, [1, 2, 3, 4]);

        try
        {
            var transcript = await provider.TranscribeAsync([audioPath]);

            Assert.Equal("https://asr.example.com/v1/audio/transcriptions", handler.RequestUri?.ToString());
            Assert.Equal("Bearer", handler.AuthorizationScheme);
            Assert.Equal("test-key", handler.AuthorizationParameter);
            Assert.Contains("multipart/form-data", handler.ContentType);
            var segment = Assert.Single(transcript.Segments);
            Assert.Equal(TimeSpan.FromSeconds(1.25), segment.Start);
            Assert.Equal(TimeSpan.FromSeconds(3.5), segment.End);
            Assert.Equal("done", segment.Text);
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    [Fact]
    public async Task TranscribeAsync_SplitsLongWav_AndOffsetsSegments()
    {
        var handler = new CaptureHandler();
        using var httpClient = new HttpClient(handler);
        var provider = CreateProvider(httpClient);
        var audioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        CreateSilentWav(audioPath, TimeSpan.FromMinutes(11));

        try
        {
            var transcript = await provider.TranscribeAsync([audioPath]);

            Assert.Equal(3, handler.RequestCount);
            Assert.Equal(3, transcript.Segments.Count);
            Assert.Equal(TimeSpan.FromSeconds(1.25), transcript.Segments[0].Start);
            Assert.Equal(TimeSpan.FromSeconds(301.25), transcript.Segments[1].Start);
            Assert.Equal(TimeSpan.FromSeconds(601.25), transcript.Segments[2].Start);
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    [Fact]
    public async Task TranscribeAsync_WhenSegmentsHaveNoTimestamps_AssignsContinuousRanges()
    {
        var handler = new CaptureHandler("""
        {
          "text": "first second",
          "segments": [
            { "text": "first segment" },
            { "text": "second segment is longer" }
          ]
        }
        """);
        using var httpClient = new HttpClient(handler);
        var provider = CreateProvider(httpClient);
        var audioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        CreateSilentWav(audioPath, TimeSpan.FromSeconds(10));

        try
        {
            var transcript = await provider.TranscribeAsync([audioPath]);

            Assert.Equal(2, transcript.Segments.Count);
            Assert.Equal(TimeSpan.Zero, transcript.Segments[0].Start);
            Assert.True(transcript.Segments[0].End > transcript.Segments[0].Start);
            Assert.Equal(transcript.Segments[0].End, transcript.Segments[1].Start);
            Assert.Equal(TimeSpan.FromSeconds(10), transcript.Segments[1].End);
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    [Fact]
    public async Task TranscribeAsync_WithMiMoAsr_UsesChatCompletionsInputAudio()
    {
        var handler = new CaptureHandler("""
        {
          "choices": [
            {
              "message": {
                "role": "assistant",
                "content": "测试转写结果。"
              }
            }
          ]
        }
        """);
        using var httpClient = new HttpClient(handler);
        var provider = new OpenAiCompatibleAsrProvider(httpClient, new AsrOptions
        {
            Provider = "openai-compatible",
            Endpoint = "https://token-plan-cn.xiaomimimo.com/v1",
            ApiKey = "test-key",
            Model = "mimo-v2.5-asr"
        });
        var audioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        CreateSilentWav(audioPath, TimeSpan.FromSeconds(1));

        try
        {
            var transcript = await provider.TranscribeAsync([audioPath]);

            Assert.Equal("https://token-plan-cn.xiaomimimo.com/v1/chat/completions", handler.RequestUri?.ToString());
            Assert.Equal("application/json; charset=utf-8", handler.ContentType);
            Assert.Contains("\"model\":\"mimo-v2.5-asr\"", handler.RequestBody);
            Assert.Contains("\"type\":\"input_audio\"", handler.RequestBody);
            Assert.Contains("\"format\":\"wav\"", handler.RequestBody);
            Assert.DoesNotContain("\"type\":\"text\"", handler.RequestBody);
            var segment = Assert.Single(transcript.Segments);
            Assert.Equal("测试转写结果。", segment.Text);
            Assert.Equal(Path.GetFileNameWithoutExtension(audioPath), segment.Speaker);
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    [Fact]
    public async Task TranscribeAsync_WithMiMoAsr_SplitsWavBeforeUploading()
    {
        var handler = new CaptureHandler("""
        {
          "choices": [
            {
              "message": {
                "role": "assistant",
                "content": "分片转写。"
              }
            }
          ]
        }
        """);
        using var httpClient = new HttpClient(handler);
        var provider = new OpenAiCompatibleAsrProvider(httpClient, new AsrOptions
        {
            Provider = "openai-compatible",
            Endpoint = "https://token-plan-cn.xiaomimimo.com/v1",
            ApiKey = "test-key",
            Model = "mimo-v2.5-asr"
        });
        var audioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        CreateSilentWav(audioPath, TimeSpan.FromMinutes(3));

        try
        {
            var transcript = await provider.TranscribeAsync([audioPath]);

            Assert.Equal(2, handler.RequestCount);
            Assert.Equal(2, transcript.Segments.Count);
            Assert.Equal(TimeSpan.Zero, transcript.Segments[0].Start);
            Assert.Equal(TimeSpan.FromMinutes(2), transcript.Segments[1].Start);
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    private static OpenAiCompatibleAsrProvider CreateProvider(HttpClient httpClient) =>
        new(httpClient, new AsrOptions
        {
            Provider = "openai-compatible",
            Endpoint = "https://asr.example.com",
            ApiKey = "test-key",
            Model = "whisper-1"
        });

    private static void CreateSilentWav(string path, TimeSpan duration)
    {
        var format = new WaveFormat(8000, 16, 1);
        var bytesRemaining = (int)(format.AverageBytesPerSecond * duration.TotalSeconds);
        var buffer = new byte[format.AverageBytesPerSecond];
        using var writer = new WaveFileWriter(path, format);
        while (bytesRemaining > 0)
        {
            var bytesToWrite = Math.Min(buffer.Length, bytesRemaining);
            writer.Write(buffer, 0, bytesToWrite);
            bytesRemaining -= bytesToWrite;
        }
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        private readonly string _responseBody;

        public CaptureHandler(string? responseBody = null)
        {
            _responseBody = responseBody ?? """
                {
                  "text": "done",
                  "segments": [
                    { "start": 1.25, "end": 3.5, "text": "done" }
                  ]
                }
                """;
        }

        public Uri? RequestUri { get; private set; }
        public string? AuthorizationScheme { get; private set; }
        public string? AuthorizationParameter { get; private set; }
        public string ContentType { get; private set; } = "";
        public string RequestBody { get; private set; } = "";
        public int RequestCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            RequestUri = request.RequestUri;
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            ContentType = request.Content?.Headers.ContentType?.ToString() ?? "";

            if (request.Content is not null)
            {
                RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_responseBody)
            };
        }
    }
}
