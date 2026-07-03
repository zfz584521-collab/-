using System.Security.Cryptography;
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
    public string BuildPayload(DeliveryMessage message) => BuildPayload(message, secret: null);
    public string BuildPayload(DeliveryMessage message, string? secret) => BuildPayloadCore(message, secret);

    public async Task SendAsync(
        string webhookUrl,
        DeliveryMessage message,
        string? secret = null,
        CancellationToken cancellationToken = default)
    {
        using var content = new StringContent(BuildPayloadCore(message, secret), Encoding.UTF8, "application/json");
        using var response = await _httpClient.PostAsync(BuildWebhookUrl(webhookUrl, secret), content, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        ValidateResponse(responseText);
    }

    protected abstract string BuildPayloadCore(DeliveryMessage message, string? secret);

    protected virtual string BuildWebhookUrl(string webhookUrl, string? secret) => webhookUrl;

    protected virtual void ValidateResponse(string responseText)
    {
    }

    protected static void EnsureJsonCodeSuccess(string responseText, string codeProperty, string messageProperty)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            return;
        }

        using var document = JsonDocument.Parse(responseText);
        var root = document.RootElement;
        if (!root.TryGetProperty(codeProperty, out var code))
        {
            return;
        }

        var isSuccess = code.ValueKind switch
        {
            JsonValueKind.Number => code.TryGetInt32(out var value) && value == 0,
            JsonValueKind.String => code.GetString() is "0" or "success",
            _ => false
        };
        if (isSuccess)
        {
            return;
        }

        var message = root.TryGetProperty(messageProperty, out var errorMessage)
            ? errorMessage.ToString()
            : responseText;
        throw new InvalidOperationException(message);
    }
}

public sealed class DingTalkWebhookSender : JsonWebhookSender
{
    public DingTalkWebhookSender(HttpClient httpClient) : base(httpClient)
    {
    }

    public override string Type => "dingtalk";

    protected override string BuildPayloadCore(DeliveryMessage message, string? secret) =>
        JsonSerializer.Serialize(new
        {
            msgtype = "markdown",
            markdown = new
            {
                title = message.Title,
                text = message.Markdown
            }
        }, JsonOptions);

    protected override string BuildWebhookUrl(string webhookUrl, string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return webhookUrl;
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        var stringToSign = $"{timestamp}\n{secret}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var sign = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign)));
        var separator = webhookUrl.Contains('?') ? "&" : "?";
        return $"{webhookUrl}{separator}timestamp={timestamp}&sign={Uri.EscapeDataString(sign)}";
    }

    protected override void ValidateResponse(string responseText) =>
        EnsureJsonCodeSuccess(responseText, "errcode", "errmsg");
}

public sealed class FeishuWebhookSender : JsonWebhookSender
{
    public FeishuWebhookSender(HttpClient httpClient) : base(httpClient)
    {
    }

    public override string Type => "feishu";

    protected override string BuildPayloadCore(DeliveryMessage message, string? secret)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var signedFields = string.IsNullOrWhiteSpace(secret)
            ? new Dictionary<string, object>()
            : new Dictionary<string, object>
            {
                ["timestamp"] = timestamp,
                ["sign"] = BuildFeishuSign(timestamp, secret)
            };

        signedFields["msg_type"] = "interactive";
        signedFields["card"] = new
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
        };

        return JsonSerializer.Serialize(signedFields, JsonOptions);
    }

    private static string BuildFeishuSign(string timestamp, string secret)
    {
        var stringToSign = $"{timestamp}\n{secret}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(stringToSign));
        return Convert.ToBase64String(hmac.ComputeHash([]));
    }

    protected override void ValidateResponse(string responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            return;
        }

        using var document = JsonDocument.Parse(responseText);
        var root = document.RootElement;
        var codeProperty = root.TryGetProperty("code", out _) ? "code" : "StatusCode";
        var messageProperty = root.TryGetProperty("msg", out _) ? "msg" : "StatusMessage";
        EnsureJsonCodeSuccess(responseText, codeProperty, messageProperty);
    }
}

public sealed class WeComWebhookSender : JsonWebhookSender
{
    public WeComWebhookSender(HttpClient httpClient) : base(httpClient)
    {
    }

    public override string Type => "wecom";

    protected override string BuildPayloadCore(DeliveryMessage message, string? secret) =>
        JsonSerializer.Serialize(new
        {
            msgtype = "markdown",
            markdown = new
            {
                content = $"# {message.Title}\n\n{message.Markdown}"
            }
        }, JsonOptions);

    protected override void ValidateResponse(string responseText) =>
        EnsureJsonCodeSuccess(responseText, "errcode", "errmsg");
}
