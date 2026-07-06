namespace MeetingMinutes.Core.Configuration;

public sealed record AsrProviderPreset(
    string Provider,
    string DisplayName,
    string DefaultEndpoint,
    string DefaultModel,
    string DefaultRegion,
    bool IsImplemented,
    string Notes);

public static class AsrProviderCatalog
{
    private static readonly IReadOnlyList<AsrProviderPreset> Presets =
    [
        new("local-command", "本地命令 ASR", "", "sensevoice-small", "", true, "调用本机命令或脚本转写音频，不需要公网；命令输出纯文本或 JSON 均可。"),
        new("placeholder", "占位 ASR（离线模板）", "", "sensevoice-small", "", true, "不请求真实 ASR 服务。"),
        new("openai-compatible", "OpenAI-compatible", "https://your-asr.example.com/v1/audio/transcriptions", "whisper-1", "", true, "兼容 /v1/audio/transcriptions multipart 协议。"),
        new("aliyun-nls", "阿里云智能语音交互 / 通义音频", "https://dashscope.aliyuncs.com/api/v1/services/audio/asr/transcription", "paraformer-v2", "cn-beijing", true, "使用 DashScope Paraformer 录音文件识别 RESTful API；需要可公网访问的音频 URL。"),
        new("tencent-cloud-asr", "腾讯云语音识别 ASR", "https://asr.tencentcloudapi.com", "16k_zh", "ap-shanghai", false, "需要腾讯云 TC3-HMAC-SHA256 签名；录音文件识别通常需要音频 URL。"),
        new("iflytek-asr", "科大讯飞开放平台", "https://iat-api.xfyun.cn/v2/iat", "iat", "", false, "需要讯飞 AppId/APIKey/APISecret 鉴权。"),
        new("volcengine-asr", "火山引擎语音识别", "https://openspeech.bytedance.com/api/v3/auc/bigmodel/submit", "bigmodel", "cn-north-1", true, "使用火山引擎录音文件 submit/query 流程；需要可公网访问的音频 URL。"),
        new("deepgram", "Deepgram", "https://api.deepgram.com/v1/listen", "nova-2", "", false, "需要 Deepgram listen API 适配。"),
        new("assemblyai", "AssemblyAI", "https://api.assemblyai.com/v2/transcript", "best", "", false, "需要先上传音频，再创建 transcript 任务并轮询。"),
        new("azure-speech", "Azure Speech to Text", "https://{region}.stt.speech.microsoft.com/speech/recognition/conversation/cognitiveservices/v1", "zh-CN", "eastasia", false, "需要 Azure Speech 区域端点和订阅密钥。"),
        new("google-cloud-speech", "Google Cloud Speech-to-Text", "https://speech.googleapis.com/v1/speech:recognize", "latest_long", "", false, "需要 Google Cloud OAuth/API Key 和请求体适配。"),
        new("aws-transcribe", "AWS Transcribe", "https://transcribe.{region}.amazonaws.com", "standard", "ap-southeast-1", false, "需要 AWS SigV4 签名和异步任务流程。")
    ];

    public static IReadOnlyList<AsrProviderPreset> All => Presets;

    public static AsrProviderPreset? Find(string? provider) =>
        string.IsNullOrWhiteSpace(provider)
            ? null
            : Presets.FirstOrDefault(item => item.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase));

    public static bool IsSupported(string? provider) => Find(provider) is not null;

    public static bool IsImplemented(string? provider) => Find(provider)?.IsImplemented == true;
}
