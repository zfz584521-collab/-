using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;

namespace MeetingMinutes.Infrastructure.AI;

public sealed class LocalCommandLlmProvider : ILLMProvider
{
    private readonly LlmOptions _options;

    public LocalCommandLlmProvider(LlmOptions options)
    {
        _options = options;
    }

    public async Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.LocalCommand))
        {
            throw new InvalidOperationException("Local command LLM is missing LocalCommand.");
        }

        var promptFile = Path.Combine(Path.GetTempPath(), "meeting-minutes-llm", $"{Guid.NewGuid():N}.md");
        Directory.CreateDirectory(Path.GetDirectoryName(promptFile)!);
        await File.WriteAllTextAsync(promptFile, BuildPrompt(messages), Encoding.UTF8, cancellationToken);

        try
        {
            var output = await RunCommandAsync(promptFile, cancellationToken);
            return ParseOutput(output);
        }
        finally
        {
            TryDelete(promptFile);
        }
    }

    private async Task<string> RunCommandAsync(string promptFile, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _options.LocalCommand!,
            Arguments = ExpandTemplate(_options.LocalArguments ?? "{promptFile}", promptFile),
            WorkingDirectory = ResolveWorkingDirectory(promptFile),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        ApplyEnvironment(startInfo);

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
            throw new InvalidOperationException("Local command LLM failed to start.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.TimeoutSeconds, 5, 1800)));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new TimeoutException("Local command LLM timed out.");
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
                ? $"Local command LLM failed with exit code {process.ExitCode}."
                : $"Local command LLM failed with exit code {process.ExitCode}: {error}");
        }

        return stdout.ToString().Trim();
    }

    private string ResolveWorkingDirectory(string promptFile) =>
        string.IsNullOrWhiteSpace(_options.LocalWorkingDirectory)
            ? Path.GetDirectoryName(promptFile) ?? Environment.CurrentDirectory
            : Path.GetFullPath(_options.LocalWorkingDirectory);

    private void ApplyEnvironment(ProcessStartInfo startInfo)
    {
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            startInfo.Environment["DEDAO_BRAIN_API_KEY"] = _options.ApiKey;
            startInfo.Environment["MEETING_MINUTES_LLM_API_KEY"] = _options.ApiKey;
        }

        if (!string.IsNullOrWhiteSpace(_options.Model))
        {
            startInfo.Environment["DEDAO_BRAIN_MODEL"] = _options.Model;
            startInfo.Environment["MEETING_MINUTES_LLM_MODEL"] = _options.Model;
        }
    }

    private static string ExpandTemplate(string template, string promptFile) =>
        template.Replace("{promptFile}", promptFile, StringComparison.Ordinal);

    private static string BuildPrompt(IReadOnlyList<ChatMessage> messages)
    {
        var builder = new StringBuilder();
        foreach (var message in messages)
        {
            builder.AppendLine($"## {message.Role}");
            builder.AppendLine(message.Content);
            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string ParseOutput(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            throw new InvalidOperationException("Local command LLM returned empty output.");
        }

        if (!LooksLikeJson(output))
        {
            return output.Trim();
        }

        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;
        foreach (var name in new[] { "text", "result", "content", "answer", "message" })
        {
            if (root.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String)
            {
                var value = property.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return output.Trim();
    }

    private static bool LooksLikeJson(string value)
    {
        var trimmed = value.TrimStart();
        return trimmed.StartsWith('{') || trimmed.StartsWith('[');
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best effort temp-file cleanup.
        }
    }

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
