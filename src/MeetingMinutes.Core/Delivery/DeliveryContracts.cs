namespace MeetingMinutes.Core.Delivery;

public sealed record DeliveryMessage(string Title, string Markdown, DeliveryAttachment? Attachment = null);

public sealed record DeliveryAttachment(string FilePath, string FileName, string ContentType);

public static class DeliveryMessageFormatter
{
    private const string TruncatedNotice = "\n\n> 内容过长，已截断。完整纪要请查看会议目录中的 minutes.md。";

    public static string TruncateMarkdown(string markdown, int maxCharacters)
    {
        if (maxCharacters <= 0 || markdown.Length <= maxCharacters)
        {
            return markdown;
        }

        if (TruncatedNotice.Length >= maxCharacters)
        {
            return TruncatedNotice[..maxCharacters];
        }

        var contentLength = Math.Max(0, maxCharacters - TruncatedNotice.Length);
        return markdown[..contentLength].TrimEnd() + TruncatedNotice;
    }

    public static IReadOnlyList<string> SplitMarkdown(string markdown, int maxCharacters)
    {
        if (maxCharacters <= 0 || markdown.Length <= maxCharacters)
        {
            return [markdown];
        }

        var segments = new List<string>();
        var remaining = markdown;
        while (remaining.Length > maxCharacters)
        {
            var splitIndex = FindSplitIndex(remaining, maxCharacters);
            segments.Add(remaining[..splitIndex].TrimEnd());
            remaining = remaining[splitIndex..].TrimStart();
        }

        if (!string.IsNullOrWhiteSpace(remaining))
        {
            segments.Add(remaining);
        }

        return segments;
    }

    private static int FindSplitIndex(string markdown, int maxCharacters)
    {
        var paragraphBreak = markdown.LastIndexOf("\n\n", maxCharacters, StringComparison.Ordinal);
        if (paragraphBreak > maxCharacters / 3)
        {
            return paragraphBreak;
        }

        var lineBreak = markdown.LastIndexOf('\n', maxCharacters);
        if (lineBreak > maxCharacters / 3)
        {
            return lineBreak;
        }

        return maxCharacters;
    }
}

public interface IWebhookSender
{
    string Type { get; }
    bool SupportsFileAttachments { get; }
    string BuildPayload(DeliveryMessage message);
    Task SendAsync(
        string webhookUrl,
        DeliveryMessage message,
        string? secret = null,
        CancellationToken cancellationToken = default);
    Task SendFileAsync(
        string webhookUrl,
        DeliveryAttachment attachment,
        string? secret = null,
        CancellationToken cancellationToken = default);
}
