using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MeetingMinutes.Core.Delivery;

namespace MeetingMinutes.Infrastructure.Delivery;

public abstract class JsonWebhookSender : IWebhookSender
{
    protected static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly HttpClient _httpClient;

    protected JsonWebhookSender(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public abstract string Type { get; }
    public abstract string BuildPayload(DeliveryMessage message);

    public async Task SendAsync(string webhookUrl, DeliveryMessage message, CancellationToken cancellationToken = default)
    {
        using var content = new StringContent(BuildPayload(message), Encoding.UTF8, "application/json");
        using var response = await _httpClient.PostAsync(webhookUrl, content, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}

public sealed class DingTalkWebhookSender : JsonWebhookSender
{
    public DingTalkWebhookSender(HttpClient httpClient) : base(httpClient)
    {
    }

    public override string Type => "dingtalk";

    public override string BuildPayload(DeliveryMessage message) =>
        JsonSerializer.Serialize(new
        {
            msgtype = "markdown",
            markdown = new
            {
                title = message.Title,
                text = message.Markdown
            }
        }, JsonOptions);
}

public sealed class FeishuWebhookSender : JsonWebhookSender
{
    public FeishuWebhookSender(HttpClient httpClient) : base(httpClient)
    {
    }

    public override string Type => "feishu";

    public override string BuildPayload(DeliveryMessage message) =>
        JsonSerializer.Serialize(new
        {
            msg_type = "interactive",
            card = new
            {
                header = new
                {
                    title = new { tag = "plain_text", content = message.Title }
                },
                elements = new object[]
                {
                    new
                    {
                        tag = "markdown",
                        content = message.Markdown
                    }
                }
            }
        }, JsonOptions);
}

public sealed class WeComWebhookSender : JsonWebhookSender
{
    public WeComWebhookSender(HttpClient httpClient) : base(httpClient)
    {
    }

    public override string Type => "wecom";

    public override string BuildPayload(DeliveryMessage message) =>
        JsonSerializer.Serialize(new
        {
            msgtype = "markdown",
            markdown = new
            {
                content = $"# {message.Title}\n\n{message.Markdown}"
            }
        }, JsonOptions);
}
