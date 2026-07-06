using System.Net;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Infrastructure.AI;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class VolcengineAsrProviderTests
{
    [Fact]
    public async Task TranscribeAsync_SubmitsAndQueriesWithVolcengineHeaders()
    {
        var handler = new CaptureHandler();
        using var httpClient = new HttpClient(handler);
        var provider = new VolcengineAsrProvider(httpClient, new AsrOptions
        {
            Provider = "volcengine-asr",
            Endpoint = "https://openspeech.bytedance.com/api/v3/auc/bigmodel/submit",
            QueryEndpoint = "https://openspeech.bytedance.com/api/v3/auc/bigmodel/query",
            ApiKey = "access-key",
            AppId = "app-key",
            SecretKey = "volc.bigasr.auc",
            Model = "bigmodel",
            AudioFileUrlTemplate = "https://audio.example.com/{fileName}"
        });
        var audioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(audioPath, [1, 2, 3, 4]);

        try
        {
            var transcript = await provider.TranscribeAsync([audioPath]);

            Assert.Equal(2, handler.Requests.Count);
            Assert.Equal("https://openspeech.bytedance.com/api/v3/auc/bigmodel/submit", handler.Requests[0].Uri);
            Assert.Equal("app-key", handler.Requests[0].Header("X-Api-App-Key"));
            Assert.Equal("access-key", handler.Requests[0].Header("X-Api-Access-Key"));
            Assert.Equal("volc.bigasr.auc", handler.Requests[0].Header("X-Api-Resource-Id"));
            Assert.Contains(Path.GetFileName(audioPath), handler.Requests[0].Body);
            Assert.Equal("https://openspeech.bytedance.com/api/v3/auc/bigmodel/query", handler.Requests[1].Uri);
            Assert.Equal("request-1", handler.Requests[1].Header("X-Api-Request-Id"));

            var segment = Assert.Single(transcript.Segments);
            Assert.Equal(TimeSpan.FromMilliseconds(120), segment.Start);
            Assert.Equal(TimeSpan.FromMilliseconds(880), segment.End);
            Assert.Equal("火山识别成功。", segment.Text);
        }
        finally
        {
            File.Delete(audioPath);
        }
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public List<RequestInfo> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RequestInfo(
                request.RequestUri?.ToString() ?? "",
                request.Headers.ToDictionary(item => item.Key, item => string.Join(",", item.Value), StringComparer.OrdinalIgnoreCase),
                body));

            if (Requests.Count == 1)
            {
                var response = Json("""{ "task_id": "request-1", "status": "submitted" }""");
                response.Headers.TryAddWithoutValidation("X-Api-Status-Code", "20000000");
                response.Headers.TryAddWithoutValidation("X-Api-Request-Id", "request-1");
                return response;
            }

            var queryResponse = Json("""
            {
              "status": "succeeded",
              "result": {
                "utterances": [
                  { "start_time": 120, "end_time": 880, "text": "火山识别成功。", "speaker_id": 0 }
                ]
              }
            }
            """);
            queryResponse.Headers.TryAddWithoutValidation("X-Api-Status-Code", "20000000");
            return queryResponse;
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(body)
            };
    }

    private sealed record RequestInfo(
        string Uri,
        IReadOnlyDictionary<string, string> Headers,
        string Body)
    {
        public string Header(string name) => Headers.TryGetValue(name, out var value) ? value : "";
    }
}
