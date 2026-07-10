# 小米 MiMo Token Plan 接入与使用说明

本文说明如何在本工具中接入小米 MiMo Token Plan，重点是 ASR 语音转写配置，同时列出当前套餐中常见模型的配置方式和适用场景。

> 说明：以下接入信息来自小米 MiMo 控制台 Token Plan 页面。文档中不保存真实 API Key，请在本机 `appsettings.json` 中填写。

## 1. 接入信息

控制台信息：

- OpenAI 兼容 Base URL：`https://token-plan-cn.xiaomimimo.com/v1`
- Anthropic 兼容 Base URL：`https://token-plan-cn.xiaomimimo.com/anthropic`
- ASR 模型：`mimo-v2.5-asr`
- Chat 模型：`mimo-v2.5`、`mimo-v2.5-pro`
- TTS 模型：`mimo-v2.5-tts`、`mimo-v2.5-tts-voiceclone`、`mimo-v2.5-tts-voicedesign`

截图顶部提示旧模型名称已失效，应统一使用 V2.5 系列模型名。

## 2. 本项目 ASR 配置

配置文件位置：

```text
src/MeetingMinutes.App/appsettings.json
```

当前项目已配置为小米 MiMo ASR：

```json
{
  "Asr": {
    "Provider": "openai-compatible",
    "Endpoint": "https://token-plan-cn.xiaomimimo.com/v1",
    "Model": "mimo-v2.5-asr",
    "ApiKey": "你的 Token Plan API Key",
    "LocalCommand": null,
    "LocalArguments": "{audioFile}",
    "LocalOutputFormat": "auto"
  }
}
```

字段说明：

- `Provider` 必须为 `openai-compatible`。
- `Endpoint` 填 Base URL 即可。MiMo ASR 实际走 `/v1/chat/completions` 的 `input_audio` 请求格式，程序会在检测到 `mimo-v2.5-asr` 时自动适配。
- `Model` 使用 `mimo-v2.5-asr`。
- `ApiKey` 使用 Token Plan 页面中的专属 API Key。
- `LocalCommand` 设为 `null`，表示不再使用本地 SenseVoice 脚本。

注意：MiMo Token Plan 的 `mimo-v2.5-asr` 不使用 OpenAI Whisper 风格的 `/v1/audio/transcriptions` multipart 上传接口。如果日志中出现 `404 Not Found`，通常表示仍在走旧的转写路径，请确认程序已更新到包含 MiMo ASR 兼容层的版本。

MiMo 网关限制单次 base64 音频最大约 50MB。当前程序会在使用 `mimo-v2.5-asr` 时自动把 WAV 规范化为 16kHz、单声道、16bit，并按约 2 分钟一片上传，避免长会议录音触发 `user content exceeded maximum size limit for audio base64 data`。

## 3. 可选 LLM 配置

本工具的 LLM 用于把 ASR 转写生成会议纪要。MiMo Token Plan 也可以作为 OpenAI-compatible Chat Completions 服务使用。

如需把纪要生成也切到 MiMo，可配置：

```json
{
  "Llm": {
    "Provider": "openai-compatible",
    "BaseUrl": "https://token-plan-cn.xiaomimimo.com/v1",
    "Model": "mimo-v2.5",
    "ApiKey": "你的 Token Plan API Key",
    "Temperature": 0.2,
    "TimeoutSeconds": 120
  }
}
```

模型选择建议：

| 模型 | 推荐用途 | 配置位置 |
| --- | --- | --- |
| `mimo-v2.5-asr` | 会议录音转写 | `Asr.Model` |
| `mimo-v2.5` | 日常纪要生成，速度和成本更均衡 | `Llm.Model` |
| `mimo-v2.5-pro` | 更复杂的图纸会审、技术评审、长会议整理 | `Llm.Model` |
| `mimo-v2.5-tts` | 普通语音合成 | 当前项目暂未接入 |
| `mimo-v2.5-tts-voiceclone` | 声音复刻 | 当前项目暂未接入 |
| `mimo-v2.5-tts-voicedesign` | 声音设计 | 当前项目暂未接入 |

当前项目只需要 ASR 和 LLM。TTS 系列模型属于语音合成，不参与“录音转写和会议纪要生成”主流程。

## 4. 推荐使用流程

### 4.1 启动程序

在项目根目录执行：

```powershell
.\run-app.cmd
```

或开发模式启动：

```powershell
powershell.exe -ExecutionPolicy Bypass -File .\scripts\dev.ps1 run
```

### 4.2 测试 ASR

1. 打开主界面。
2. 点击“测试ASR音频”。
3. 选择一段 5 到 20 秒的中文语音文件。
4. 查看日志中的转写预览。

如果测试成功，说明 `Endpoint`、`Model`、`ApiKey` 和网络链路可用。

如果失败并出现 `Param Incorrect`，检查请求中是否混入文本提示。MiMo ASR 的音频请求不需要额外 text prompt，网关会自动注入转写提示。

如果失败并出现 `audio base64 data (max: 50MB)`，说明当前运行的程序仍在整段上传大音频；请关闭旧窗口，重新运行 `run-app.cmd`，让新版本分片逻辑生效。

### 4.3 录制会议并生成纪要

1. 打开腾讯会议或钉钉会议。
2. 点击“开始录音”。
3. 会议结束后点击“停止录音”。
4. 程序会自动调用 MiMo ASR 转写，再调用 LLM 或本地模板生成纪要。
5. 输出文件位于会议目录中：
   - `minutes.md`
   - `minutes.docx`
   - `metadata.json`
   - `audio/`

## 5. 常见问题

### 5.1 模型名称报错

控制台提示旧模型名称已失效时，确认配置中使用的是 V2.5 系列：

```json
{
  "Model": "mimo-v2.5-asr"
}
```

不要继续使用旧的 MiMo-V2 模型名。

### 5.2 ASR 没有转写结果

检查顺序：

1. `Asr.Provider` 是否为 `openai-compatible`。
2. `Asr.Endpoint` 是否为 `https://token-plan-cn.xiaomimimo.com/v1`。
3. `Asr.Model` 是否为 `mimo-v2.5-asr`。
4. `Asr.ApiKey` 是否完整。
5. 录音文件是否为空或过小。
6. 使用“测试ASR音频”单独验证。

### 5.3 纪要内容仍然像模板

ASR 只负责转写。正式纪要质量由 LLM 决定。

如果 `Llm.ApiKey` 为空，或 LLM 服务不可用，程序会回退到本地模板生成纪要。需要智能总结时，应同时配置 `Llm`。

### 5.4 是否需要 Anthropic Base URL

当前项目的 LLM 客户端走 OpenAI-compatible Chat Completions，因此使用：

```text
https://token-plan-cn.xiaomimimo.com/v1
```

`https://token-plan-cn.xiaomimimo.com/anthropic` 适合 Claude/Anthropic 协议客户端，本项目默认不使用。

## 6. 安全建议

- 不要把真实 API Key 写入公开文档、截图或提交到公共仓库。
- 分享配置时只保留脱敏后的前后几位，例如 `tp-****...****`。
- 如果怀疑 Key 泄露，应在小米 MiMo 控制台重新生成或禁用旧 Key。
- 正式会议录音可能包含敏感信息，测试 ASR 时优先使用短测试音频。
