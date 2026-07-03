using System.Net;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Infrastructure.AI;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class OpenAiCompatibleLlmProviderTests
{
    [Fact]
    public async Task CompleteAsync_SendsChatRequest_AndParsesContent()
    {
        var handler = new CaptureHandler();
        using var httpClient = new HttpClient(handler);
        var provider = new OpenAiCompatibleLlmProvider(httpClient, new LlmOptions
        {
            BaseUrl = "https://llm.example.com/v1",
            ApiKey = "test-key",
            Model = "deepseek-chat",
            Temperature = 0.1
        });

        var content = await provider.CompleteAsync(
            [new ChatMessage("user", "生成会议纪要")]);

        Assert.Equal("https://llm.example.com/v1/chat/completions", handler.RequestUri?.ToString());
        Assert.Equal("Bearer", handler.AuthorizationScheme);
        Assert.Equal("test-key", handler.AuthorizationParameter);
        Assert.Contains("\"model\":\"deepseek-chat\"", handler.Body);
        Assert.Contains("\"temperature\":0.1", handler.Body);
        Assert.Equal("# 会议纪要\n\n已生成。", content);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? AuthorizationScheme { get; private set; }
        public string? AuthorizationParameter { get; private set; }
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            Body = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {
                  "choices": [
                    {
                      "message": {
                        "content": "# 会议纪要\n\n已生成。"
                      }
                    }
                  ]
                }
                """)
            };
        }
    }
}
