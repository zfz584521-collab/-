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
}

