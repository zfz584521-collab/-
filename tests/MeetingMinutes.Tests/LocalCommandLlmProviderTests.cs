using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Infrastructure.AI;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class LocalCommandLlmProviderTests
{
    [Fact]
    public async Task CompleteAsync_ReadsPlainTextOutput()
    {
        using var temp = new TempDirectory();
        var provider = new LocalCommandLlmProvider(new LlmOptions
        {
            Provider = "local-command",
            LocalCommand = "cmd.exe",
            LocalArguments = "/c echo OK",
            TimeoutSeconds = 30
        });

        var result = await provider.CompleteAsync([new ChatMessage("user", "ping")]);

        Assert.Equal("OK", result);
    }

    [Fact]
    public async Task CompleteAsync_ReadsJsonTextOutput()
    {
        using var temp = new TempDirectory();
        var script = temp.CreateFile(
            "emit-json.cmd",
            """
            @echo off
            echo {"text":"minutes from cli"}
            """);
        var provider = new LocalCommandLlmProvider(new LlmOptions
        {
            Provider = "local-command",
            LocalCommand = "cmd.exe",
            LocalArguments = $"/c \"\"{script}\" \"{{promptFile}}\"\"",
            TimeoutSeconds = 30
        });

        var result = await provider.CompleteAsync([new ChatMessage("user", "ping")]);

        Assert.Equal("minutes from cli", result);
    }

    private sealed class TempDirectory : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "meeting-minutes-tests", Guid.NewGuid().ToString("N"));

        public TempDirectory()
        {
            Directory.CreateDirectory(_path);
        }

        public string CreateFile(string fileName, string content)
        {
            var path = Path.Combine(_path, fileName);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(_path))
            {
                Directory.Delete(_path, recursive: true);
            }
        }
    }
}
