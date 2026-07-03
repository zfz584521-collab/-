# 会议记录自动触发录音及生成

Windows 单机版会议录音与纪要工具骨架，面向新能源工程技术会议场景。

## 当前能力

- 自动检测腾讯会议、钉钉会议进程和窗口标题。
- 桌面端提供手动开始/停止录音按钮，并支持配置检测到会议后自动开始/停止录音。
- 录音会生成独立会议目录和 `metadata.json`。
- 定义 ASR、LLM、纪要生成、群机器人分发、得到大脑插件接口。
- 支持 OpenAI-compatible ASR 配置，可接入兼容 `/v1/audio/transcriptions` 的转写服务。
- 内置新能源工程会议纪要 Markdown 模板。
- 支持 OpenAI-compatible LLM 配置，便于接入国内大模型生成正式纪要。
- 支持钉钉、飞书、企业微信群机器人消息格式。
- 支持会后人工确认发送，并将发送结果保存为 `delivery.json`。

## 项目结构

```text
docs/                           产品与架构文档
src/MeetingMinutes.App          WPF 桌面应用
src/MeetingMinutes.Core         核心领域模型与接口
src/MeetingMinutes.Infrastructure Windows 检测、录音、模型和分发实现
tests/MeetingMinutes.Tests      单元测试
```

## 环境要求

- Windows 10/11
- .NET 8 SDK
- 可选：腾讯会议、钉钉会议客户端

本项目支持把 .NET 8 SDK 安装在项目内 `.dotnet/` 目录。准备好 SDK 后可执行：

```powershell
powershell.exe -ExecutionPolicy Bypass -File .\scripts\dev.ps1 restore
powershell.exe -ExecutionPolicy Bypass -File .\scripts\dev.ps1 build
powershell.exe -ExecutionPolicy Bypass -File .\scripts\dev.ps1 test
powershell.exe -ExecutionPolicy Bypass -File .\scripts\dev.ps1 run
powershell.exe -ExecutionPolicy Bypass -File .\scripts\dev.ps1 package
```

如果本机没有全局安装 .NET Desktop Runtime，不要直接双击 `MeetingMinutes.App.exe`，否则 Windows 会提示安装 .NET。请改用项目根目录的启动脚本，它会使用项目内 `.dotnet/`：

```powershell
.\run-app.cmd
powershell.exe -ExecutionPolicy Bypass -File .\scripts\run-app.ps1
```

## 首版使用方式

1. 编辑 `src/MeetingMinutes.App/appsettings.json`。
2. 配置录音保存目录、模型、群机器人 webhook。
3. 启动桌面应用。
4. 打开腾讯会议或钉钉会议，观察检测状态。
5. 点击“开始录音”或“停止录音”进行手动控制。

默认不会自动录音，避免误录。需要实测自动录音时，可以在桌面窗口里勾选“检测到会议自动开始”和“会议结束自动停止”；这只影响当前运行。确认策略稳定后，可以在 `Recording` 中持久开启：

```json
{
  "AutoStartOnMeetingDetected": true,
  "AutoStopOnMeetingEnded": true
}
```

`AutoStartOnMeetingDetected` 控制检测到会议开始时自动录音；`AutoStopOnMeetingEnded` 控制会议结束确认后自动停止录音并生成纪要。

钉钉会议实测窗口由 `tblive.exe` 承载，标题为 `钉钉会议`；检测器会枚举顶层窗口标题，所以诊断里看到 `tblive(...): 钉钉会议` 即表示已命中。

停止录音后，应用会检查录音文件是否存在以及是否过小；如果某条轨道只有 WAV 头或几乎为空，会在运行日志中提示“录音轨道可能无有效音频”。

系统声和麦克风会分别启动：其中一路不可用时，应用会尽量继续录制另一条可用音轨，并在运行日志中显示“录音提示”。如果两条音轨都无法启动，才会中止本次录音。

默认 ASR 使用占位实现。配置兼容 OpenAI 音频转写接口的服务后，可在 `Asr` 中启用真实转写：

```json
{
  "Provider": "openai-compatible",
  "Endpoint": "https://your-asr.example.com",
  "Model": "whisper-1",
  "ApiKey": "your-api-key"
}
```

`Endpoint` 可以填写服务根地址、`/v1` 地址，或完整的 `/v1/audio/transcriptions` 地址。应用会以 multipart 表单上传录音文件，并请求 `verbose_json` 响应。

默认 LLM 没有配置真实 API Key 时，应用会使用本地模板生成纪要。配置兼容 OpenAI Chat Completions 的服务后，可在 `Llm` 中启用真实纪要生成：

```json
{
  "Provider": "openai-compatible",
  "BaseUrl": "https://api.deepseek.com",
  "Model": "deepseek-chat",
  "ApiKey": "your-api-key",
  "Temperature": 0.2,
  "TimeoutSeconds": 120
}
```

`BaseUrl` 可以填写服务根地址、`/v1` 地址，或完整的 `/v1/chat/completions` 地址。若 LLM 调用失败，应用会在日志中提示并回退到本地模板，避免丢失本次会议资料。

生成纪要后，如果 `Delivery.RequireReviewBeforeSend` 为 `true`，桌面窗口会启用“发送纪要”按钮，人工确认后再发送到已启用且配置了 webhook 的目标。发送结果会保存到会议目录的 `delivery.json`。如果关闭人工确认，停止录音并生成纪要后会自动发送。

`Delivery.MaxMarkdownCharacters` 用于控制群内单条 Markdown 长度，默认 3500；超过限制时会按段发送，并在标题中标注 `(1/3)` 这类序号。钉钉和飞书 webhook 支持配置 `Secret`：钉钉会在请求 URL 上追加 `timestamp` / `sign`，飞书会在消息 payload 中加入 `timestamp` / `sign`。企业微信群机器人当前不需要 secret。发送时会解析常见业务错误码，并把失败原因写入运行日志和 `delivery.json`。

应用启动时会在运行日志输出配置诊断，包括 ASR/LLM 是否仍是占位或缺少 Key、录音轨道是否都关闭、发送目标是否缺少 webhook 或类型不支持。点击“发送纪要”前也会再次检查发送配置，尽量把问题暴露在真正请求 webhook 之前。

桌面窗口提供“测试模型”“测试发送”“测试ASR音频”“打开配置”“复制诊断”“设备诊断”按钮。“测试模型”会检查 ASR/LLM 配置，并在 LLM ApiKey 存在时发起一条很短的 Chat Completions 请求；“测试ASR音频”会让你手动选择一段短音频上传转写，并在日志中显示转写预览。“测试发送”会在确认后向已启用的群机器人目标发送一条短测试消息。“复制诊断”会复制脱敏后的 Provider、Endpoint、Model、启用目标和诊断结果，不包含 ApiKey、Secret 或 webhook query token。“设备诊断”会输出默认系统声捕获状态和麦克风设备列表。

窗口中的“最近会议”会扫描 `recordings/` 下的历史会议目录。可以勾选“仅有纪要”过滤，选中会议后会显示纪要摘要、发送状态和音频状态；点击“打开目录”可打开会议资料目录，点击“载入纪要”可把旧纪要设为待发送内容，再点击“发送纪要”重新发送。如果历史会议存在失败发送记录，“重试失败”会只重试上次失败的目标。

`src/MeetingMinutes.App/appsettings.example.json` 提供了真实 ASR、LLM 和钉钉/飞书/企业微信 webhook 的配置模板。完整联调顺序和发布检查见 `docs/联调与发布清单.md`。
发布目录下如果缺少 `appsettings.json` 但存在 `appsettings.example.json`，应用首次启动会自动复制生成一份配置文件。

## 打包发布

执行：

```powershell
powershell.exe -ExecutionPolicy Bypass -File .\scripts\dev.ps1 package
```

默认生成自包含 `win-x64` 发布包：

```text
artifacts/publish/MeetingMinutes-win-x64/
artifacts/publish/MeetingMinutes-win-x64.zip
```

如目标电脑已安装 .NET Desktop Runtime，可直接调用 `scripts/package.ps1` 并传入 `-FrameworkDependent` 生成更小的包。

## 重要说明

仅靠会议室电脑录到的混音，无法 100% 自动识别每个真实参会人的姓名。首版先提供说话人分离接口和人工姓名映射设计，后续可结合会议字幕、参会人列表或活动发言人数据增强。
