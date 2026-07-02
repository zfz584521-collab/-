namespace MeetingMinutes.Core.Delivery;

public sealed record DeliveryMessage(string Title, string Markdown);

public interface IWebhookSender
{
    string Type { get; }
    string BuildPayload(DeliveryMessage message);
    Task SendAsync(string webhookUrl, DeliveryMessage message, CancellationToken cancellationToken = default);
}

