using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Data;
using MeetingMinutes.Core.Configuration;

namespace MeetingMinutes.App;

public partial class ServiceConfigWindow
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<DeliveryTargetOptions> _deliveryTargets;
    private bool _isLoadingControls;

    public ServiceConfigWindow(AppSettings settings, string settingsPath)
    {
        InitializeComponent();

        _settings = CloneSettings(settings);
        _deliveryTargets = new ObservableCollection<DeliveryTargetOptions>(_settings.Delivery.Targets);
        AsrProviderComboBox.ItemsSource = AsrProviderCatalog.All.Select(AsrProviderComboBoxItem.FromPreset).ToList();
        AsrProviderComboBox.SelectionChanged += AsrProviderComboBox_SelectionChanged;
        DeliveryTargetsGrid.ItemsSource = _deliveryTargets;
        ConfigPathText.Text = $"配置文件：{settingsPath}";

        LoadControls();
    }

    public AppSettings UpdatedSettings => _settings;
    public ServiceConfigRequestedAction RequestedAction { get; private set; } = ServiceConfigRequestedAction.Save;

    private void LoadControls()
    {
        _isLoadingControls = true;
        AsrProviderComboBox.Text = _settings.Asr.Provider;
        AsrEndpointTextBox.Text = _settings.Asr.Endpoint ?? "";
        AsrModelTextBox.Text = _settings.Asr.Model;
        AsrApiKeyPasswordBox.Password = _settings.Asr.ApiKey ?? "";
        AsrApiKeyTextBox.Text = _settings.Asr.ApiKey ?? "";
        AsrSecretKeyPasswordBox.Password = _settings.Asr.SecretKey ?? "";
        AsrSecretKeyTextBox.Text = _settings.Asr.SecretKey ?? "";
        AsrResourceIdTextBox.Text = _settings.Asr.ResourceId ?? "";
        AsrAppIdTextBox.Text = _settings.Asr.AppId ?? "";
        AsrRegionTextBox.Text = _settings.Asr.Region ?? "";
        AsrAudioFileUrlTemplateTextBox.Text = _settings.Asr.AudioFileUrlTemplate ?? "";
        AsrQueryEndpointTextBox.Text = _settings.Asr.QueryEndpoint ?? "";
        AsrLocalCommandTextBox.Text = _settings.Asr.LocalCommand ?? "";
        AsrLocalArgumentsTextBox.Text = _settings.Asr.LocalArguments ?? "";
        AsrLocalWorkingDirectoryTextBox.Text = _settings.Asr.LocalWorkingDirectory ?? "";
        AsrLocalOutputFormatComboBox.Text = _settings.Asr.LocalOutputFormat ?? "auto";
        _isLoadingControls = false;
        UpdateAsrProviderHint();

        LlmProviderComboBox.Text = _settings.Llm.Provider;
        LlmBaseUrlTextBox.Text = _settings.Llm.BaseUrl;
        LlmModelTextBox.Text = _settings.Llm.Model;
        LlmApiKeyPasswordBox.Password = _settings.Llm.ApiKey ?? "";
        LlmApiKeyTextBox.Text = _settings.Llm.ApiKey ?? "";
        LlmTemperatureTextBox.Text = _settings.Llm.Temperature.ToString("0.###");
        LlmTimeoutTextBox.Text = _settings.Llm.TimeoutSeconds.ToString();
        MinutesTemplateComboBox.Text = _settings.Llm.MinutesTemplate.Name;
        MinutesTemplateMarkdownTextBox.Text = _settings.Llm.MinutesTemplate.Markdown ?? "";
        LlmCustomPromptTextBox.Text = _settings.Llm.CustomPrompt ?? "";

        RequireReviewCheckBox.IsChecked = _settings.Delivery.RequireReviewBeforeSend;
        MaxMarkdownCharactersTextBox.Text = _settings.Delivery.MaxMarkdownCharacters.ToString();
    }

    private void AsrProviderComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isLoadingControls || AsrProviderComboBox.SelectedItem is not AsrProviderComboBoxItem item)
        {
            UpdateAsrProviderHint();
            return;
        }

        AsrProviderComboBox.Text = item.Provider;
        if (string.IsNullOrWhiteSpace(AsrEndpointTextBox.Text))
        {
            AsrEndpointTextBox.Text = item.DefaultEndpoint;
        }

        if (string.IsNullOrWhiteSpace(AsrModelTextBox.Text) ||
            AsrModelTextBox.Text.Equals("sensevoice-small", StringComparison.OrdinalIgnoreCase) ||
            AsrModelTextBox.Text.Equals("whisper-1", StringComparison.OrdinalIgnoreCase))
        {
            AsrModelTextBox.Text = item.DefaultModel;
        }

        if (string.IsNullOrWhiteSpace(AsrRegionTextBox.Text))
        {
            AsrRegionTextBox.Text = item.DefaultRegion;
        }

        if (item.Provider.Equals("volcengine-asr", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(AsrResourceIdTextBox.Text))
        {
            AsrResourceIdTextBox.Text = "volc.seedasr.auc";
        }

        if (item.Provider.Equals("local-command", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(AsrLocalOutputFormatComboBox.Text))
        {
            AsrLocalOutputFormatComboBox.Text = "auto";
        }

        UpdateAsrProviderHint(item.Provider);
    }

    private void SaveButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        SaveWithAction(ServiceConfigRequestedAction.Save);
    }

    private void SaveAndTestModelButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        SaveWithAction(ServiceConfigRequestedAction.SaveAndTestModel);
    }

    private void SaveAndTestAsrButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        SaveWithAction(ServiceConfigRequestedAction.SaveAndTestAsr);
    }

    private void SaveAndTestDeliveryButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        SaveWithAction(ServiceConfigRequestedAction.SaveAndTestDelivery);
    }

    private void SaveWithAction(ServiceConfigRequestedAction action)
    {
        if (!TryApplyControls())
        {
            return;
        }

        RequestedAction = action;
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
                !string.IsNullOrWhiteSpace(item.Keyword) ||
                item.Enabled)
            .Select(item => new DeliveryTargetOptions
            {
                Name = NormalizeOptionalText(item.Name) ?? "",
                Type = NormalizeOptionalText(item.Type) ?? "dingtalk",
                WebhookUrl = NormalizeOptionalText(item.WebhookUrl) ?? "",
                Secret = NormalizeOptionalText(item.Secret),
                Keyword = NormalizeOptionalText(item.Keyword),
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
        _settings.Asr.ApiKey = NormalizeOptionalText(GetSecretText(AsrApiKeyPasswordBox, AsrApiKeyTextBox, ShowAsrApiKeyCheckBox));
        _settings.Asr.SecretKey = NormalizeOptionalText(GetSecretText(AsrSecretKeyPasswordBox, AsrSecretKeyTextBox, ShowAsrSecretKeyCheckBox));
        _settings.Asr.ResourceId = NormalizeOptionalText(AsrResourceIdTextBox.Text);
        _settings.Asr.AppId = NormalizeOptionalText(AsrAppIdTextBox.Text);
        _settings.Asr.Region = NormalizeOptionalText(AsrRegionTextBox.Text);
        _settings.Asr.AudioFileUrlTemplate = NormalizeOptionalText(AsrAudioFileUrlTemplateTextBox.Text);
        _settings.Asr.QueryEndpoint = NormalizeOptionalText(AsrQueryEndpointTextBox.Text);
        _settings.Asr.LocalCommand = NormalizeOptionalText(AsrLocalCommandTextBox.Text);
        _settings.Asr.LocalArguments = NormalizeOptionalText(AsrLocalArgumentsTextBox.Text);
        _settings.Asr.LocalWorkingDirectory = NormalizeOptionalText(AsrLocalWorkingDirectoryTextBox.Text);
        _settings.Asr.LocalOutputFormat = NormalizeOptionalText(AsrLocalOutputFormatComboBox.Text);

        _settings.Llm.Provider = NormalizeOptionalText(LlmProviderComboBox.Text) ?? "openai-compatible";
        _settings.Llm.BaseUrl = NormalizeOptionalText(LlmBaseUrlTextBox.Text) ?? "https://api.deepseek.com";
        _settings.Llm.Model = NormalizeOptionalText(LlmModelTextBox.Text) ?? "deepseek-chat";
        _settings.Llm.ApiKey = NormalizeOptionalText(GetSecretText(LlmApiKeyPasswordBox, LlmApiKeyTextBox, ShowLlmApiKeyCheckBox));
        _settings.Llm.Temperature = temperature;
        _settings.Llm.TimeoutSeconds = timeoutSeconds;
        _settings.Llm.MinutesTemplate.Name = NormalizeOptionalText(MinutesTemplateComboBox.Text) ?? "new-energy-project";
        _settings.Llm.MinutesTemplate.Markdown = NormalizeOptionalText(MinutesTemplateMarkdownTextBox.Text);
        _settings.Llm.CustomPrompt = NormalizeOptionalText(LlmCustomPromptTextBox.Text);

        _settings.Delivery.RequireReviewBeforeSend = RequireReviewCheckBox.IsChecked == true;
        _settings.Delivery.MaxMarkdownCharacters = maxMarkdownCharacters;
        _settings.Delivery.Targets = targets;
        return true;
    }

    private void ShowAsrApiKeyCheckBox_Changed(object sender, System.Windows.RoutedEventArgs e)
    {
        SyncSecretVisibility(AsrApiKeyPasswordBox, AsrApiKeyTextBox, ShowAsrApiKeyCheckBox.IsChecked == true);
    }

    private void ShowAsrSecretKeyCheckBox_Changed(object sender, System.Windows.RoutedEventArgs e)
    {
        SyncSecretVisibility(AsrSecretKeyPasswordBox, AsrSecretKeyTextBox, ShowAsrSecretKeyCheckBox.IsChecked == true);
    }

    private void ShowLlmApiKeyCheckBox_Changed(object sender, System.Windows.RoutedEventArgs e)
    {
        SyncSecretVisibility(LlmApiKeyPasswordBox, LlmApiKeyTextBox, ShowLlmApiKeyCheckBox.IsChecked == true);
    }

    private static string GetSecretText(
        System.Windows.Controls.PasswordBox passwordBox,
        System.Windows.Controls.TextBox textBox,
        System.Windows.Controls.CheckBox showCheckBox) =>
        showCheckBox.IsChecked == true ? textBox.Text : passwordBox.Password;

    private static void SyncSecretVisibility(
        System.Windows.Controls.PasswordBox passwordBox,
        System.Windows.Controls.TextBox textBox,
        bool show)
    {
        if (show)
        {
            textBox.Text = passwordBox.Password;
            textBox.Visibility = System.Windows.Visibility.Visible;
            passwordBox.Visibility = System.Windows.Visibility.Collapsed;
            return;
        }

        passwordBox.Password = textBox.Text;
        passwordBox.Visibility = System.Windows.Visibility.Visible;
        textBox.Visibility = System.Windows.Visibility.Collapsed;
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

    private void UpdateAsrProviderHint(string? provider = null)
    {
        var selectedProvider = provider ?? AsrProviderComboBox.Text;
        if (selectedProvider.Equals("local-command", StringComparison.OrdinalIgnoreCase))
        {
            AsrProviderHintText.Text = "本地命令 ASR：LocalCommand 填可执行程序，LocalArguments 可用 {audioFile}、{fileName}、{fileNameWithoutExtension}。stdout 可输出纯文本，或 JSON：{\"text\":\"...\"} / {\"segments\":[{\"start\":0,\"end\":1,\"speaker\":\"A\",\"text\":\"...\"}]}。";
            return;
        }

        var preset = AsrProviderCatalog.Find(selectedProvider);
        AsrProviderHintText.Text = preset is null
            ? "请选择已知 ASR 厂商，或填 openai-compatible 使用兼容 /v1/audio/transcriptions 的服务。"
            : $"{preset.DisplayName}：{preset.Notes} AudioUrlTemplate 可填写把本地音频映射为公网地址的模板，例如 https://example.com/audio/{{fileName}}。";
    }
}

public sealed record AsrProviderComboBoxItem(
    string Provider,
    string DisplayName,
    string DefaultEndpoint,
    string DefaultModel,
    string DefaultRegion)
{
    public static AsrProviderComboBoxItem FromPreset(AsrProviderPreset preset) =>
        new(preset.Provider, $"{preset.DisplayName} ({preset.Provider})", preset.DefaultEndpoint, preset.DefaultModel, preset.DefaultRegion);

    public override string ToString() => DisplayName;
}

public enum ServiceConfigRequestedAction
{
    Save,
    SaveAndTestModel,
    SaveAndTestAsr,
    SaveAndTestDelivery
}

public sealed class SecretMaskConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrWhiteSpace(value as string) ? "" : "******";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() ?? "";
}
