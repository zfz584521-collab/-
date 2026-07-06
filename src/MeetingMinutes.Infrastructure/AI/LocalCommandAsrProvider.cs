using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Meetings;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class LocalCommandAsrProvider : IASRProvider
{
    private readonly AsrOptions _options;

    public LocalCommandAsrProvider(AsrOptions options)
    {
        _options = options;
    }

    public async Task<Transcript> TranscribeAsync(IReadOnlyList<string> audioFiles, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.LocalCommand))
        {
            throw new InvalidOperationException("本地命令 ASR 缺少 LocalCommand。");
        }

        var transcript = new Transcript();
        foreach (var audioFile in audioFiles)
        {
            var output = await RunCommandAsync(audioFile, cancellationToken);
            foreach (var segment in ParseOutput(output, audioFile))
            {
                transcript.Segments.Add(segment);
            }
        }

        return transcript;
    }

    private async Task<string> RunCommandAsync(string audioFile, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(audioFile);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("ASR 音频文件不存在。", fullPath);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _options.LocalCommand!,
            Arguments = ExpandTemplate(_options.LocalArguments ?? "{audioFile}", fullPath),
            WorkingDirectory = ResolveWorkingDirectory(fullPath),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                stdout.AppendLine(e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                stderr.AppendLine(e.Data);
            }
        };

        if (!process.Start())
        {
            throw new InvalidOperationException("本地 ASR 命令启动失败。");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new TimeoutException("本地 ASR 命令超过 30 分钟未结束。");
        }
        catch
        {
            TryKill(process);
            throw;
        }

        if (process.ExitCode != 0)
        {
            var error = stderr.ToString().Trim();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error)
                ? $"本地 ASR 命令失败，退出码 {process.ExitCode}。"
                : $"本地 ASR 命令失败，退出码 {process.ExitCode}：{error}");
        }

        return stdout.ToString().Trim();
    }

    private string ResolveWorkingDirectory(string audioFile) =>
        string.IsNullOrWhiteSpace(_options.LocalWorkingDirectory)
            ? Path.GetDirectoryName(audioFile) ?? Environment.CurrentDirectory
            : Path.GetFullPath(_options.LocalWorkingDirectory);

    private static string ExpandTemplate(string template, string audioFile)
    {
        var fileName = Path.GetFileName(audioFile);
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(audioFile);
        return template
            .Replace("{audioFile}", audioFile, StringComparison.Ordinal)
            .Replace("{fileName}", fileName, StringComparison.Ordinal)
            .Replace("{fileNameWithoutExtension}", fileNameWithoutExtension, StringComparison.Ordinal);
    }

    private IReadOnlyList<TranscriptSegment> ParseOutput(string output, string audioFile)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        var format = _options.LocalOutputFormat?.Trim();
        if (format?.Equals("text", StringComparison.OrdinalIgnoreCase) == true)
        {
            return [BuildPlainTextSegment(output, audioFile)];
        }

        if (format?.Equals("json", StringComparison.OrdinalIgnoreCase) == true || LooksLikeJson(output))
        {
            return ParseJsonOutput(output, audioFile);
        }

        return [BuildPlainTextSegment(output, audioFile)];
    }

    private static IReadOnlyList<TranscriptSegment> ParseJsonOutput(string output, string audioFile)
    {
        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;
        if (root.TryGetProperty("segments", out var segmentsElement) &&
            segmentsElement.ValueKind == JsonValueKind.Array)
        {
            var segments = new List<TranscriptSegment>();
            foreach (var item in segmentsElement.EnumerateArray())
            {
                var text = GetString(item, "text");
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                segments.Add(new TranscriptSegment(
                    GetTimeSpan(item, "start"),
                    GetTimeSpan(item, "end"),
                    GetString(item, "speaker") ?? "Speaker 1",
                    text,
                    GetDouble(item, "confidence")));
            }

            return segments.Count == 0
                ? [BuildPlainTextSegment(output, audioFile)]
                : segments;
        }

        var rootText = GetString(root, "text") ?? GetString(root, "result") ?? GetString(root, "transcript");
        return string.IsNullOrWhiteSpace(rootText)
            ? [BuildPlainTextSegment(output, audioFile)]
            : [BuildPlainTextSegment(rootText, audioFile)];
    }

    private static TranscriptSegment BuildPlainTextSegment(string text, string audioFile) =>
        new(TimeSpan.Zero, TimeSpan.Zero, Path.GetFileNameWithoutExtension(audioFile), text.Trim());

    private static bool LooksLikeJson(string value)
    {
        var trimmed = value.TrimStart();
        return trimmed.StartsWith('{') || trimmed.StartsWith('[');
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static TimeSpan GetTimeSpan(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var property))
        {
            return TimeSpan.Zero;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var seconds))
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return property.ValueKind == JsonValueKind.String && TimeSpan.TryParse(property.GetString(), out var value)
            ? value
            : TimeSpan.Zero;
    }

    private static double? GetDouble(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.Number &&
        property.TryGetDouble(out var value)
            ? value
            : null;

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best effort cleanup after cancellation or timeout.
        }
    }
}
