namespace MeetingMinutes.Core.Configuration;

public sealed class AppSettings
{
    public DetectionOptions Detection { get; set; } = new();
    public RecordingOptions Recording { get; set; } = new();
    public AsrOptions Asr { get; set; } = new();
    public LlmOptions Llm { get; set; } = new();
    public DeliveryOptions Delivery { get; set; } = new();
}

public sealed class DetectionOptions
{
    public int PollIntervalSeconds { get; set; } = 5;
    public int EndGracePeriodSeconds { get; set; } = 60;
    public List<MeetingAppRule> Apps { get; set; } = [];
}

public sealed class MeetingAppRule
{
    public string Name { get; set; } = "";
    public List<string> ProcessNames { get; set; } = [];
    public List<string> ActiveProcessNames { get; set; } = [];
    public List<string> WindowTitleKeywords { get; set; } = [];
    public List<string> ExcludedWindowTitles { get; set; } = [];
}

public sealed class RecordingOptions
{
    public string OutputRoot { get; set; } = "recordings";
    public bool RecordSystemAudio { get; set; } = true;
    public bool RecordMicrophone { get; set; } = true;
    public bool AutoStartOnMeetingDetected { get; set; } = false;
    public bool AutoStopOnMeetingEnded { get; set; } = false;
    public string? MicrophoneDeviceName { get; set; }
}

public sealed class AsrOptions
{
    public string Provider { get; set; } = "placeholder";
    public string Model { get; set; } = "sensevoice-small";
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string? SecretKey { get; set; }
    public string? ResourceId { get; set; }
    public string? AppId { get; set; }
    public string? Region { get; set; }
    public string? AudioFileUrlTemplate { get; set; }
    public string? QueryEndpoint { get; set; }
    public string? LocalCommand { get; set; }
    public string? LocalArguments { get; set; }
    public string? LocalWorkingDirectory { get; set; }
    public string? LocalOutputFormat { get; set; }
}

public sealed class LlmOptions
{
    public string Provider { get; set; } = "openai-compatible";
    public string BaseUrl { get; set; } = "https://api.deepseek.com";
    public string Model { get; set; } = "deepseek-chat";
    public string? ApiKey { get; set; }
    public double Temperature { get; set; } = 0.2;
    public int TimeoutSeconds { get; set; } = 120;
    public string? LocalCommand { get; set; }
    public string? LocalArguments { get; set; }
    public string? LocalWorkingDirectory { get; set; }
    public string? LocalOutputFormat { get; set; }
    public MinutesTemplateOptions MinutesTemplate { get; set; } = new();
    public string? CustomPrompt { get; set; }
}

public sealed class MinutesTemplateOptions
{
    public string Name { get; set; } = "new-energy-project";
    public string? Markdown { get; set; }
}

public sealed class DeliveryOptions
{
    public bool RequireReviewBeforeSend { get; set; } = true;
    public int MaxMarkdownCharacters { get; set; } = 3500;
    public List<DeliveryTargetOptions> Targets { get; set; } = [];
}

public sealed class DeliveryTargetOptions
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "dingtalk";
    public string WebhookUrl { get; set; } = "";
    public string? Secret { get; set; }
    public string? Keyword { get; set; }
    public bool Enabled { get; set; } = false;
}
