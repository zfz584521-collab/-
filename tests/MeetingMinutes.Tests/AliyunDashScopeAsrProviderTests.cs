using System.Net;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Infrastructure.AI;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class AliyunDashScopeAsrProviderTests
{
    [Fact]
    public async Task TranscribeAsync_SubmitsPollsAndDownloadsResult()
    {
        var handler = new CaptureHandler();
        using var httpClient = new HttpClient(handler);
        var provider = new AliyunDashScopeAsrProvider(httpClient, new AsrOptions
        {
            Provider = "aliyun-nls",
            Endpoint = "https://dashscope.aliyuncs.com/api/v1/services/audio/asr/transcription",
            ApiKey = "dashscope-key",
            Model = "paraformer-v2",
            AudioFileUrlTemplate = "https://audio.example.com/{fileName}"
        });
        var audioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(audioPath, [1, 2, 3, 4]);

        try
        {
            var transcript = await provider.TranscribeAsync([audioPath]);

            Assert.Equal(3, handler.Requests.Count);
            Assert.Equal("POST", handler.Requests[0].Method);
            Assert.Equal("https://dashscope.aliyuncs.com/api/v1/services/audio/asr/transcription", handler.Requests[0].Uri);
            Assert.Equal("Bearer dashscope-key", handler.Requests[0].Authorization);
            Assert.Contains("X-DashScope-Async=enable", handler.Requests[0].Headers);
            Assert.Contains(Path.GetFileName(audioPath), handler.Requests[0].Body);
            Assert.Equal("https://dashscope.aliyuncs.com/api/v1/tasks/task-1", handler.Requests[1].Uri);

            var segment = Assert.Single(transcript.Segments);
            Assert.Equal(TimeSpan.FromMilliseconds(100), segment.Start);
            Assert.Equal(TimeSpan.FromMilliseconds(900), segment.End);
            Assert.Equal("会议开始。", segment.Text);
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
                request.Method.Method,
                request.RequestUri?.ToString() ?? "",
                request.Headers.Authorization?.ToString() ?? "",
                request.Headers.Select(item => $"{item.Key}={string.Join(",", item.Value)}").ToList(),
                body));

            if (Requests.Count == 1)
            {
                return Json("""
                {
                  "output": { "task_status": "PENDING", "task_id": "task-1" }
                }
                """);
            }

            if (Requests.Count == 2)
            {
                return Json("""
                {
                  "output": {
                    "task_status": "SUCCEEDED",
                    "results": [
                      {
                        "subtask_status": "SUCCEEDED",
                        "transcription_url": "https://result.example.com/task-1.json"
                      }
                    ]
                  }
                }
                """);
            }

            return Json("""
            {
              "transcripts": [
                {
                  "sentences": [
                    { "begin_time": 100, "end_time": 900, "text": "会议开始。", "speaker_id": 0 }
                  ]
                }
              ]
            }
            """);
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(body)
            };
    }

    private sealed record RequestInfo(
        string Method,
        string Uri,
        string Authorization,
        IReadOnlyList<string> Headers,
        string Body);
}
