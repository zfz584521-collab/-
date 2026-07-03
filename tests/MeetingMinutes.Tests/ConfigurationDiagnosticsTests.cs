using MeetingMinutes.Core.Configuration;
using Xunit;

namespace MeetingMinutes.Tests;

public sealed class ConfigurationDiagnosticsTests
{
    [Fact]
    public void Validate_Defaults_ReturnsPlaceholderAndDeliveryInfo()
    {
        var diagnostics = ConfigurationDiagnostics.Validate(new AppSettings());

        Assert.Contains(diagnostics, item => item.Area == "ASR" && item.Level == ConfigurationDiagnosticLevel.Info);
        Assert.Contains(diagnostics, item => item.Area == "LLM" && item.Level == ConfigurationDiagnosticLevel.Info);
        Assert.Contains(diagnostics, item => item.Area == "Delivery" && item.Level == ConfigurationDiagnosticLevel.Info);
    }

    [Fact]
    public void Validate_OpenAiAsrWithoutEndpointAndKey_ReturnsErrors()
    {
        var settings = new AppSettings
        {
            Asr = new AsrOptions
            {
                Provider = "openai-compatible"
            }
        };

        var diagnostics = ConfigurationDiagnostics.Validate(settings);

        Assert.Contains(diagnostics, item => item.Area == "ASR" && item.Message.Contains("Endpoint"));
        Assert.Contains(diagnostics, item => item.Area == "ASR" && item.Message.Contains("ApiKey"));
    }

    [Fact]
    public void Validate_EnabledDeliveryTargetWithoutWebhook_ReturnsError()
    {
        var settings = new AppSettings();
        settings.Delivery.Targets.Add(new DeliveryTargetOptions
        {
            Name = "项目群",
            Type = "dingtalk",
            Enabled = true
        });

        var diagnostics = ConfigurationDiagnostics.Validate(settings);

        Assert.Contains(diagnostics, item =>
            item.Area == "Delivery" &&
            item.Level == ConfigurationDiagnosticLevel.Error &&
            item.Message.Contains("WebhookUrl"));
    }

    [Fact]
    public void Validate_UnsupportedDeliveryTargetType_ReturnsError()
    {
        var settings = new AppSettings();
        settings.Delivery.Targets.Add(new DeliveryTargetOptions
        {
            Name = "项目群",
            Type = "slack",
            WebhookUrl = "https://example.com",
            Enabled = true
        });

        var diagnostics = ConfigurationDiagnostics.Validate(settings);

        Assert.Contains(diagnostics, item =>
            item.Area == "Delivery" &&
            item.Level == ConfigurationDiagnosticLevel.Error &&
            item.Message.Contains("slack"));
    }

    [Fact]
    public void BuildRedactedSummary_DoesNotExposeSecretsOrWebhookQuery()
    {
        var settings = new AppSettings
        {
            Asr = new AsrOptions
            {
                Provider = "openai-compatible",
                Endpoint = "https://asr.example.com/v1/audio/transcriptions?token=asr-token",
                ApiKey = "asr-secret"
            },
            Llm = new LlmOptions
            {
                BaseUrl = "https://llm.example.com/v1/chat/completions?token=llm-token",
                ApiKey = "llm-secret"
            }
        };
        settings.Delivery.Targets.Add(new DeliveryTargetOptions
        {
            Name = "项目群",
            Type = "dingtalk",
            WebhookUrl = "https://oapi.dingtalk.com/robot/send?access_token=webhook-secret",
            Secret = "sign-secret",
            Enabled = true
        });

        var summary = ConfigurationDiagnostics.BuildRedactedSummary(settings, "appsettings.json");

        Assert.Contains("ApiKey=(set, redacted)", summary);
        Assert.Contains("Secret=(set, redacted)", summary);
        Assert.Contains("https://oapi.dingtalk.com/robot/send", summary);
        Assert.DoesNotContain("asr-secret", summary);
        Assert.DoesNotContain("llm-secret", summary);
        Assert.DoesNotContain("sign-secret", summary);
        Assert.DoesNotContain("webhook-secret", summary);
        Assert.DoesNotContain("asr-token", summary);
        Assert.DoesNotContain("llm-token", summary);
    }
}
