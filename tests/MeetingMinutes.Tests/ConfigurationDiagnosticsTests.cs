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
    public void Validate_KnownVendorAsr_ReturnsAdapterWarning()
    {
        var settings = new AppSettings
        {
            Asr = new AsrOptions
            {
                Provider = "tencent-cloud-asr",
                Endpoint = "https://asr.tencentcloudapi.com",
                Model = "16k_zh",
                ApiKey = "token"
            }
        };

        var diagnostics = ConfigurationDiagnostics.Validate(settings);

        Assert.Contains(diagnostics, item =>
            item.Area == "ASR" &&
            item.Level == ConfigurationDiagnosticLevel.Warning &&
            item.Message.Contains("尚未内置真实转写适配器"));
        Assert.DoesNotContain(diagnostics, item =>
            item.Area == "ASR" &&
            item.Message.Contains("不支持的 ASR Provider"));
    }

    [Fact]
    public void AsrProviderCatalog_ContainsDomesticAndCloudVendors()
    {
        var providers = AsrProviderCatalog.All.Select(item => item.Provider).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("aliyun-nls", providers);
        Assert.Contains("tencent-cloud-asr", providers);
        Assert.Contains("iflytek-asr", providers);
        Assert.Contains("volcengine-asr", providers);
        Assert.Contains("deepgram", providers);
        Assert.Contains("assemblyai", providers);
        Assert.Contains("azure-speech", providers);
        Assert.Contains("google-cloud-speech", providers);
        Assert.Contains("aws-transcribe", providers);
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
                ApiKey = "asr-secret",
                SecretKey = "asr-secret-key",
                AppId = "asr-app",
                Region = "cn-shanghai",
                AudioFileUrlTemplate = "https://audio.example.com/files/{fileName}?token=audio-token"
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
        Assert.Contains("SecretKey=(set, redacted)", summary);
        Assert.Contains("AppId=asr-app", summary);
        Assert.Contains("Region=cn-shanghai", summary);
        Assert.Contains("https://audio.example.com/files/%7BfileName%7D", summary);
        Assert.Contains("Secret=(set, redacted)", summary);
        Assert.Contains("https://oapi.dingtalk.com/robot/send", summary);
        Assert.DoesNotContain("asr-secret", summary);
        Assert.DoesNotContain("asr-secret-key", summary);
        Assert.DoesNotContain("audio-token", summary);
        Assert.DoesNotContain("llm-secret", summary);
        Assert.DoesNotContain("sign-secret", summary);
        Assert.DoesNotContain("webhook-secret", summary);
        Assert.DoesNotContain("asr-token", summary);
        Assert.DoesNotContain("llm-token", summary);
    }
}
