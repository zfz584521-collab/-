using System.Text;

namespace MeetingMinutes.Core.Configuration;

public enum ConfigurationDiagnosticLevel
{
    Info,
    Warning,
    Error
}

public sealed record ConfigurationDiagnostic(
    ConfigurationDiagnosticLevel Level,
    string Area,
    string Message);

public static class ConfigurationDiagnostics
{
    private static readonly HashSet<string> SupportedDeliveryTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "dingtalk",
        "feishu",
        "wecom"
    };

    public static IReadOnlyList<ConfigurationDiagnostic> Validate(AppSettings settings)
    {
        var diagnostics = new List<ConfigurationDiagnostic>();
        ValidateDetection(settings, diagnostics);
        ValidateRecording(settings, diagnostics);
        ValidateAsr(settings, diagnostics);
        ValidateLlm(settings, diagnostics);
        ValidateDelivery(settings, diagnostics);
        return diagnostics;
    }

    public static string BuildRedactedSummary(AppSettings settings, string? settingsPath = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("会议纪要工具脱敏诊断");
        builder.AppendLine($"生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        if (!string.IsNullOrWhiteSpace(settingsPath))
        {
            builder.AppendLine($"配置文件：{settingsPath}");
        }

        builder.AppendLine();
        builder.AppendLine("[Recording]");
        builder.AppendLine($"OutputRoot={settings.Recording.OutputRoot}");
        builder.AppendLine($"RecordSystemAudio={settings.Recording.RecordSystemAudio}");
        builder.AppendLine($"RecordMicrophone={settings.Recording.RecordMicrophone}");
        builder.AppendLine($"AutoStartOnMeetingDetected={settings.Recording.AutoStartOnMeetingDetected}");
        builder.AppendLine($"AutoStopOnMeetingEnded={settings.Recording.AutoStopOnMeetingEnded}");
        builder.AppendLine($"MicrophoneDeviceName={FormatOptional(settings.Recording.MicrophoneDeviceName)}");

        builder.AppendLine();
        builder.AppendLine("[ASR]");
        builder.AppendLine($"Provider={settings.Asr.Provider}");
        builder.AppendLine($"Endpoint={FormatUriWithoutQuery(settings.Asr.Endpoint)}");
        builder.AppendLine($"Model={settings.Asr.Model}");
        builder.AppendLine($"ApiKey={FormatSecretState(settings.Asr.ApiKey)}");

        builder.AppendLine();
        builder.AppendLine("[LLM]");
        builder.AppendLine($"Provider={settings.Llm.Provider}");
        builder.AppendLine($"BaseUrl={FormatUriWithoutQuery(settings.Llm.BaseUrl)}");
        builder.AppendLine($"Model={settings.Llm.Model}");
        builder.AppendLine($"ApiKey={FormatSecretState(settings.Llm.ApiKey)}");
        builder.AppendLine($"Temperature={settings.Llm.Temperature}");
        builder.AppendLine($"TimeoutSeconds={settings.Llm.TimeoutSeconds}");

        builder.AppendLine();
        builder.AppendLine("[Delivery]");
        builder.AppendLine($"RequireReviewBeforeSend={settings.Delivery.RequireReviewBeforeSend}");
        builder.AppendLine($"MaxMarkdownCharacters={settings.Delivery.MaxMarkdownCharacters}");
        foreach (var target in settings.Delivery.Targets)
        {
            builder.AppendLine($"Target={FormatOptional(target.Name)}; Type={target.Type}; Enabled={target.Enabled}; Webhook={FormatUriWithoutQuery(target.WebhookUrl)}; Secret={FormatSecretState(target.Secret)}");
        }

        builder.AppendLine();
        builder.AppendLine("[Diagnostics]");
        foreach (var diagnostic in Validate(settings))
        {
            builder.AppendLine($"{diagnostic.Level} {diagnostic.Area}: {diagnostic.Message}");
        }

        return builder.ToString();
    }

    private static void ValidateDetection(AppSettings settings, List<ConfigurationDiagnostic> diagnostics)
    {
        if (settings.Detection.Apps.Count == 0)
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Warning, "Detection", "未配置会议检测规则。"));
        }

        if (settings.Detection.PollIntervalSeconds <= 0)
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Warning, "Detection", "检测轮询间隔应大于 0 秒，将在运行时按 1 秒处理。"));
        }
    }

    private static void ValidateRecording(AppSettings settings, List<ConfigurationDiagnostic> diagnostics)
    {
        if (!settings.Recording.RecordSystemAudio && !settings.Recording.RecordMicrophone)
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Error, "Recording", "系统声和麦克风录制都已关闭，无法开始录音。"));
        }

        if (string.IsNullOrWhiteSpace(settings.Recording.OutputRoot))
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Error, "Recording", "录音输出目录为空。"));
        }
    }

    private static void ValidateAsr(AppSettings settings, List<ConfigurationDiagnostic> diagnostics)
    {
        if (settings.Asr.Provider.Equals("placeholder", StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Info, "ASR", "ASR 当前使用占位实现，不会生成真实转写。"));
            return;
        }

        if (!settings.Asr.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Warning, "ASR", $"不支持的 ASR Provider：{settings.Asr.Provider}。"));
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.Asr.Endpoint))
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Error, "ASR", "OpenAI-compatible ASR 缺少 Endpoint。"));
        }

        if (string.IsNullOrWhiteSpace(settings.Asr.ApiKey))
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Error, "ASR", "OpenAI-compatible ASR 缺少 ApiKey。"));
        }
    }

    private static void ValidateLlm(AppSettings settings, List<ConfigurationDiagnostic> diagnostics)
    {
        if (!settings.Llm.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Warning, "LLM", $"不支持的 LLM Provider：{settings.Llm.Provider}，将使用本地模板。"));
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.Llm.ApiKey))
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Info, "LLM", "LLM ApiKey 为空，将使用本地模板生成纪要。"));
        }

        if (string.IsNullOrWhiteSpace(settings.Llm.BaseUrl))
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Error, "LLM", "OpenAI-compatible LLM 缺少 BaseUrl。"));
        }
    }

    private static void ValidateDelivery(AppSettings settings, List<ConfigurationDiagnostic> diagnostics)
    {
        if (settings.Delivery.MaxMarkdownCharacters < 500)
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Warning, "Delivery", "MaxMarkdownCharacters 小于 500，群内消息可能被拆得过碎。"));
        }

        var enabledTargets = settings.Delivery.Targets.Where(item => item.Enabled).ToList();
        if (enabledTargets.Count == 0)
        {
            diagnostics.Add(new(ConfigurationDiagnosticLevel.Info, "Delivery", "未启用群机器人发送目标。"));
            return;
        }

        foreach (var target in enabledTargets)
        {
            var name = string.IsNullOrWhiteSpace(target.Name) ? "(未命名目标)" : target.Name;
            if (string.IsNullOrWhiteSpace(target.WebhookUrl))
            {
                diagnostics.Add(new(ConfigurationDiagnosticLevel.Error, "Delivery", $"{name} 已启用但缺少 WebhookUrl。"));
            }

            if (!SupportedDeliveryTypes.Contains(target.Type))
            {
                diagnostics.Add(new(ConfigurationDiagnosticLevel.Error, "Delivery", $"{name} 使用了不支持的发送类型：{target.Type}。"));
            }

            if (target.Type.Equals("wecom", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(target.Secret))
            {
                diagnostics.Add(new(ConfigurationDiagnosticLevel.Info, "Delivery", $"{name} 是企业微信群机器人，Secret 配置会被忽略。"));
            }
        }
    }

    private static string FormatOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "(empty)" : value;

    private static string FormatSecretState(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "(empty)" : "(set, redacted)";

    private static string FormatUriWithoutQuery(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "(empty)";
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return uri.GetLeftPart(UriPartial.Path);
        }

        return value.Contains('?', StringComparison.Ordinal)
            ? value[..value.IndexOf('?', StringComparison.Ordinal)]
            : value;
    }
}
