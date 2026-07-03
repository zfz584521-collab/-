using MeetingMinutes.Core.Delivery;
using MeetingMinutes.Infrastructure.Delivery;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class WebhookPayloadTests
{
    [Fact]
    public void DingTalkPayload_Contains_MarkdownMessage()
    {
        var sender = new DingTalkWebhookSender(new HttpClient());

        var payload = sender.BuildPayload(new DeliveryMessage("会议纪要", "## 摘要"));

        Assert.Contains("markdown", payload);
        Assert.Contains("会议纪要", payload);
    }

    [Fact]
    public void FeishuPayload_Contains_InteractiveCard()
    {
        var sender = new FeishuWebhookSender(new HttpClient());

        var payload = sender.BuildPayload(new DeliveryMessage("会议纪要", "## 摘要"));

        Assert.Contains("interactive", payload);
        Assert.Contains("会议纪要", payload);
        Assert.Contains("## 摘要", payload);
    }

    [Fact]
    public void WeComPayload_Contains_MarkdownContent()
    {
        var sender = new WeComWebhookSender(new HttpClient());

        var payload = sender.BuildPayload(new DeliveryMessage("会议纪要", "## 摘要"));

        Assert.Contains("markdown", payload);
        Assert.Contains("# 会议纪要", payload);
        Assert.Contains("## 摘要", payload);
    }

    [Fact]
    public async Task DingTalkSendAsync_WithSecret_AppendsSignatureQuery()
    {
        var handler = new CaptureHandler("""{"errcode":0,"errmsg":"ok"}""");
        var sender = new DingTalkWebhookSender(new HttpClient(handler));

        await sender.SendAsync(
            "https://oapi.dingtalk.com/robot/send?access_token=test",
            new DeliveryMessage("会议纪要", "## 摘要"),
            "secret");

        Assert.Contains("timestamp=", handler.RequestUri?.Query);
        Assert.Contains("sign=", handler.RequestUri?.Query);
    }

    [Fact]
    public void FeishuPayload_WithSecret_ContainsSignatureFields()
    {
        var sender = new FeishuWebhookSender(new HttpClient());

        var payload = sender.BuildPayload(new DeliveryMessage("会议纪要", "## 摘要"), "secret");

        Assert.Contains("\"timestamp\"", payload);
        Assert.Contains("\"sign\"", payload);
    }

    [Fact]
    public void TruncateMarkdown_WhenTooLong_AppendsNotice()
    {
        var markdown = new string('会', 100);

        var result = DeliveryMessageFormatter.TruncateMarkdown(markdown, 50);

        Assert.True(result.Length <= 50);
        Assert.Contains("已截断", result);
    }

    [Fact]
    public void SplitMarkdown_WhenTooLong_ReturnsMultipleParts()
    {
        var markdown = string.Join("\n\n", Enumerable.Range(1, 8).Select(index => $"第 {index} 段内容"));

        var parts = DeliveryMessageFormatter.SplitMarkdown(markdown, 20);

        Assert.True(parts.Count > 1);
        Assert.All(parts, part => Assert.True(part.Length <= 20));
    }

    [Fact]
    public async Task DingTalkSendAsync_WhenBusinessError_ThrowsMessage()
    {
        var handler = new CaptureHandler("""{"errcode":310000,"errmsg":"keywords not in content"}""");
        var sender = new DingTalkWebhookSender(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync("https://oapi.dingtalk.com/robot/send", new DeliveryMessage("会议纪要", "## 摘要")));

        Assert.Contains("keywords", ex.Message);
    }

    [Fact]
    public async Task WeComSendAsync_WhenBusinessError_ThrowsMessage()
    {
        var handler = new CaptureHandler("""{"errcode":93000,"errmsg":"invalid webhook url"}""");
        var sender = new WeComWebhookSender(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync("https://qyapi.weixin.qq.com/cgi-bin/webhook/send", new DeliveryMessage("会议纪要", "## 摘要")));

        Assert.Contains("invalid webhook", ex.Message);
    }

    [Fact]
    public async Task FeishuSendAsync_WhenBusinessError_ThrowsMessage()
    {
        var handler = new CaptureHandler("""{"code":19021,"msg":"sign mismatch"}""");
        var sender = new FeishuWebhookSender(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync("https://open.feishu.cn/open-apis/bot/v2/hook/test", new DeliveryMessage("会议纪要", "## 摘要")));

        Assert.Contains("sign mismatch", ex.Message);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        private readonly string _responseBody;

        public CaptureHandler(string responseBody = "{}")
        {
            _responseBody = responseBody;
        }

        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(_responseBody)
            });
        }
    }
}
