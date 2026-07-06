namespace MeetingMinutes.Infrastructure.AI;

internal static class AsrUrlTemplate
{
    public static string Resolve(string? template, string audioFile)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            throw new InvalidOperationException("AudioFileUrlTemplate is empty.");
        }

        var fileName = Path.GetFileName(audioFile);
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(audioFile);
        var fullPath = Path.GetFullPath(audioFile).Replace('\\', '/');
        return template
            .Replace("{fileName}", Uri.EscapeDataString(fileName), StringComparison.OrdinalIgnoreCase)
            .Replace("{fileNameWithoutExtension}", Uri.EscapeDataString(fileNameWithoutExtension), StringComparison.OrdinalIgnoreCase)
            .Replace("{fullPath}", Uri.EscapeDataString(fullPath), StringComparison.OrdinalIgnoreCase);
    }
}
