using System.Text;
using NAudio.Wave;

namespace MeetingMinutes.Infrastructure.Recording;

public static class RecordingDeviceDiagnostics
{
    public static string Describe(string? configuredMicrophoneName = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("录音设备诊断：");

        try
        {
            using var loopback = new WasapiLoopbackCapture();
            builder.AppendLine($"系统声：默认播放设备可用，格式 {loopback.WaveFormat.SampleRate}Hz / {loopback.WaveFormat.Channels}ch。");
        }
        catch (Exception ex)
        {
            builder.AppendLine($"系统声：默认播放设备不可用 - {ex.Message}");
        }

        if (WaveInEvent.DeviceCount <= 0)
        {
            builder.AppendLine("麦克风：未发现输入设备。");
            return builder.ToString().TrimEnd();
        }

        builder.AppendLine($"麦克风：发现 {WaveInEvent.DeviceCount} 个输入设备。");
        var matchedConfiguredDevice = false;
        for (var index = 0; index < WaveInEvent.DeviceCount; index++)
        {
            var capabilities = WaveInEvent.GetCapabilities(index);
            var marker = index == 0 ? "默认" : $"#{index}";
            var matched = !string.IsNullOrWhiteSpace(configuredMicrophoneName) &&
                capabilities.ProductName.Contains(configuredMicrophoneName, StringComparison.OrdinalIgnoreCase);
            matchedConfiguredDevice |= matched;
            builder.AppendLine($"- {marker}: {capabilities.ProductName}{(matched ? "（匹配配置）" : "")}");
        }

        if (!string.IsNullOrWhiteSpace(configuredMicrophoneName) && !matchedConfiguredDevice)
        {
            builder.AppendLine($"配置的麦克风“{configuredMicrophoneName}”未命中，将回退默认麦克风。");
        }

        return builder.ToString().TrimEnd();
    }
}
