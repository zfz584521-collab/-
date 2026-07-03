using System.Collections.ObjectModel;
using System.Text.Json;
using MeetingMinutes.Core.Configuration;

namespace MeetingMinutes.App;

public partial class ServiceConfigWindow
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<DeliveryTargetOptions> _deliveryTargets;

    public ServiceConfigWindow(AppSettings settings, string settingsPath)
    {
        InitializeComponent();

        _settings = CloneSettings(settings);
        _deliveryTargets = new ObservableCollection<DeliveryTargetOptions>(_settings.Delivery.Targets);
        DeliveryTargetsGrid.ItemsSource = _deliveryTargets;
        ConfigPathText.Text = $"配置文件：{settingsPath}";

        LoadControls();
    }

    public AppSettings UpdatedSettings => _settings;

    private void LoadControls()
    {
        AsrProviderComboBox.Text = _settings.Asr.Provider;
        AsrEndpointTextBox.Text = _settings.Asr.Endpoint ?? "";
        AsrModelTextBox.Text = _settings.Asr.Model;
        AsrApiKeyTextBox.Text = _settings.Asr.ApiKey ?? "";

        LlmProviderComboBox.Text = _settings.Llm.Provider;
        LlmBaseUrlTextBox.Text = _settings.Llm.BaseUrl;
        LlmModelTextBox.Text = _settings.Llm.Model;
        LlmApiKeyTextBox.Text = _settings.Llm.ApiKey ?? "";
        LlmTemperatureTextBox.Text = _settings.Llm.Temperature.ToString("0.###");
        LlmTimeoutTextBox.Text = _settings.Llm.TimeoutSeconds.ToString();

        RequireReviewCheckBox.IsChecked = _settings.Delivery.RequireReviewBeforeSend;
        MaxMarkdownCharactersTextBox.Text = _settings.Delivery.MaxMarkdownCharacters.ToString();
    }

    private void SaveButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (!TryApplyControls())
        {
            return;
        }

        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private bool TryApplyControls()
    {
        ValidationText.Text = "";

        if (!double.TryParse(LlmTemperatureTextBox.Text.Trim(), out var temperature) ||
            temperature < 0 ||
            temperature > 2)
        {
            ValidationText.Text = "LLM Temperature 请输入 0 到 2 之间的数字。";
            return false;
        }

        if (!int.TryParse(LlmTimeoutTextBox.Text.Trim(), out var timeoutSeconds) ||
            timeoutSeconds < 5 ||
            timeoutSeconds > 600)
        {
            ValidationText.Text = "LLM TimeoutSeconds 请输入 5 到 600 之间的整数。";
            return false;
        }

        if (!int.TryParse(MaxMarkdownCharactersTextBox.Text.Trim(), out var maxMarkdownCharacters) ||
            maxMarkdownCharacters < 500)
        {
            ValidationText.Text = "Webhook 单条最大字符数至少为 500。";
            return false;
        }

        DeliveryTargetsGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true);
        DeliveryTargetsGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);

        var targets = _deliveryTargets
            .Where(item =>
                !string.IsNullOrWhiteSpace(item.Name) ||
                !string.IsNullOrWhiteSpace(item.WebhookUrl) ||
                item.Enabled)
            .Select(item => new DeliveryTargetOptions
            {
                Name = NormalizeOptionalText(item.Name) ?? "",
                Type = NormalizeOptionalText(item.Type) ?? "dingtalk",
                WebhookUrl = NormalizeOptionalText(item.WebhookUrl) ?? "",
                Secret = NormalizeOptionalText(item.Secret),
                Enabled = item.Enabled
            })
            .ToList();

        var invalidTarget = targets.FirstOrDefault(item =>
            item.Enabled &&
            (string.IsNullOrWhiteSpace(item.Name) ||
             string.IsNullOrWhiteSpace(item.WebhookUrl) ||
             !IsSupportedWebhookType(item.Type)));
        if (invalidTarget is not null)
        {
            ValidationText.Text = "启用的 Webhook 目标必须填写名称、WebhookUrl，类型只能是 dingtalk、feishu 或 wecom。";
            return false;
        }

        _settings.Asr.Provider = NormalizeOptionalText(AsrProviderComboBox.Text) ?? "placeholder";
        _settings.Asr.Endpoint = NormalizeOptionalText(AsrEndpointTextBox.Text);
        _settings.Asr.Model = NormalizeOptionalText(AsrModelTextBox.Text) ?? "whisper-1";
        _settings.Asr.ApiKey = NormalizeOptionalText(AsrApiKeyTextBox.Text);

        _settings.Llm.Provider = NormalizeOptionalText(LlmProviderComboBox.Text) ?? "openai-compatible";
        _settings.Llm.BaseUrl = NormalizeOptionalText(LlmBaseUrlTextBox.Text) ?? "https://api.deepseek.com";
        _settings.Llm.Model = NormalizeOptionalText(LlmModelTextBox.Text) ?? "deepseek-chat";
        _settings.Llm.ApiKey = NormalizeOptionalText(LlmApiKeyTextBox.Text);
        _settings.Llm.Temperature = temperature;
        _settings.Llm.TimeoutSeconds = timeoutSeconds;

        _settings.Delivery.RequireReviewBeforeSend = RequireReviewCheckBox.IsChecked == true;
        _settings.Delivery.MaxMarkdownCharacters = maxMarkdownCharacters;
        _settings.Delivery.Targets = targets;
        return true;
    }

    private static bool IsSupportedWebhookType(string type) =>
        type.Equals("dingtalk", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("feishu", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("wecom", StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeOptionalText(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static AppSettings CloneSettings(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings);
        return JsonSerializer.Deserialize<AppSettings>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new AppSettings();
    }
}
