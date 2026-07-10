using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Infrastructure.AI;
using NAudio.Wave;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class LocalCommandAsrProviderTests
{
    [Fact]
    public async Task TranscribeAsync_ReadsPlainTextOutput()
    {
        using var temp = new TempDirectory();
        var audioFile = temp.CreateWav("sample.wav");
        var provider = new LocalCommandAsrProvider(new AsrOptions
        {
            Provider = "local-command",
            LocalCommand = "cmd.exe",
            LocalArguments = "/c echo local transcript for {fileName}",
            LocalOutputFormat = "text"
        });

        var transcript = await provider.TranscribeAsync([audioFile]);

        Assert.Single(transcript.Segments);
        Assert.Equal("local transcript for sample.wav", transcript.Segments[0].Text);
    }

    [Fact]
    public async Task TranscribeAsync_ReadsJsonSegmentsOutput()
    {
        using var temp = new TempDirectory();
        var audioFile = temp.CreateWav("sample.wav");
        var script = temp.CreateFile(
            "emit-json.cmd",
            """
            @echo off
            echo {"segments":[{"start":1,"end":2,"speaker":"A","text":"json transcript","confidence":0.9}]}
            """);
        var provider = new LocalCommandAsrProvider(new AsrOptions
        {
            Provider = "local-command",
            LocalCommand = "cmd.exe",
            LocalArguments = $"/c \"\"{script}\" \"{{audioFile}}\"\"",
            LocalOutputFormat = "json"
        });

        var transcript = await provider.TranscribeAsync([audioFile]);

        Assert.Single(transcript.Segments);
        Assert.Equal(TimeSpan.FromSeconds(1), transcript.Segments[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(2), transcript.Segments[0].End);
        Assert.Equal("A", transcript.Segments[0].Speaker);
        Assert.Equal("json transcript", transcript.Segments[0].Text);
        Assert.Equal(0.9, transcript.Segments[0].Confidence);
    }

    [Fact]
    public async Task TranscribeAsync_JsonEmptySegments_DoesNotTreatJsonAsTranscriptText()
    {
        using var temp = new TempDirectory();
        var audioFile = temp.CreateWav("sample.wav");
        var script = temp.CreateFile(
            "emit-empty-json.cmd",
            """
            @echo off
            echo {"segments":[]}
            """);
        var provider = new LocalCommandAsrProvider(new AsrOptions
        {
            Provider = "local-command",
            LocalCommand = "cmd.exe",
            LocalArguments = $"/c \"\"{script}\" \"{{audioFile}}\"\"",
            LocalOutputFormat = "json"
        });

        var transcript = await provider.TranscribeAsync([audioFile]);

        Assert.Empty(transcript.Segments);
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

        public string CreateWav(string fileName)
        {
            var path = Path.Combine(_path, fileName);
            var format = new WaveFormat(8000, 16, 1);
            var buffer = new byte[format.AverageBytesPerSecond];
            using var writer = new WaveFileWriter(path, format);
            writer.Write(buffer, 0, buffer.Length);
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
