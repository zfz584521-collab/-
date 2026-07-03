using System.Net;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Infrastructure.AI;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class OpenAiCompatibleAsrProviderTests
{
    [Fact]
    public async Task TranscribeAsync_SendsMultipartRequest_AndParsesSegments()
    {
        var handler = new CaptureHandler();
        using var httpClient = new HttpClient(handler);
        var provider = new OpenAiCompatibleAsrProvider(httpClient, new AsrOptions
        {
            Provider = "openai-compatible",
            Endpoint = "https://asr.example.com",
            ApiKey = "test-key",
            Model = "whisper-1"
        });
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
            Assert.Equal("完成逆变器选型复核。", segment.Text);
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? AuthorizationScheme { get; private set; }
        public string? AuthorizationParameter { get; private set; }
        public string ContentType { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            ContentType = request.Content?.Headers.ContentType?.ToString() ?? "";

            if (request.Content is not null)
            {
                await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {
                  "text": "完成逆变器选型复核。",
                  "segments": [
                    { "start": 1.25, "end": 3.5, "text": "完成逆变器选型复核。" }
                  ]
                }
                """)
            };
        }
    }
}
