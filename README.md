# 会议记录自动触发录音及生成

Windows 单机版会议录音与纪要工具骨架，面向新能源工程技术会议场景。

## 当前能力

- 自动检测腾讯会议、钉钉会议进程和窗口标题。
- 桌面端提供手动开始/停止录音按钮。
- 录音会生成独立会议目录和 `metadata.json`。
- 定义 ASR、LLM、纪要生成、群机器人分发、得到大脑插件接口。
- 内置新能源工程会议纪要 Markdown 模板。
- 支持 OpenAI-compatible LLM 配置，便于接入国内大模型。
- 支持钉钉、飞书、企业微信群机器人消息格式。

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
```

## 首版使用方式

1. 编辑 `src/MeetingMinutes.App/appsettings.json`。
2. 配置录音保存目录、模型、群机器人 webhook。
3. 启动桌面应用。
4. 打开腾讯会议或钉钉会议，观察检测状态。
5. 点击“开始录音”或“停止录音”进行手动控制。

## 重要说明

仅靠会议室电脑录到的混音，无法 100% 自动识别每个真实参会人的姓名。首版先提供说话人分离接口和人工姓名映射设计，后续可结合会议字幕、参会人列表或活动发言人数据增强。
