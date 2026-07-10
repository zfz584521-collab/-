# Web 端开发交接文档

## 1. 当前项目位置

项目目录：

```text
E:\project\会议记录_自动触发录音及生成
```

当前解决方案：

```text
MeetingMinutes.sln
```

已有项目：

```text
src/MeetingMinutes.Core
src/MeetingMinutes.Infrastructure
src/MeetingMinutes.App
tests/MeetingMinutes.Tests
```

当前桌面版已经可运行、可打包，并已支持：

- 腾讯会议/钉钉会议检测。
- 手动和自动录音。
- ASR 转写。
- LLM 生成会议纪要。
- Word 导出。
- 钉钉、飞书、企业微信 Webhook 发送。
- 历史会议查看、重转纪要、失败重试。
- 发布版 EXE。
- 开机自启脚本。
- 自定义应用图标。

## 2. 本次新需求

把应用扩展为 Web 端，支持两种部署方式：

1. 部署到阿里云或腾讯云，所有授权用户通过公网登录账号使用。
2. 部署到公司服务器，公司内网用户通过局域网登录账号使用。

不同用户要能配置不同的：

- ASR 服务。
- LLM 服务。
- 大模型名称和参数。
- 钉钉、飞书、企业微信发送目标。
- 群机器人或个人机器人 Webhook。

## 3. 架构结论

不要新建一个完全孤立的项目仓库。

建议在当前解决方案中新增 Web 相关项目：

```text
src/MeetingMinutes.Web
src/MeetingMinutes.Worker
```

保留现有桌面端：

```text
src/MeetingMinutes.App
```

后续桌面端可以继续作为本地录音工具，也可以逐步改成本地录音助手。

## 4. 重要边界

Web 端不能直接复制桌面端的所有录音能力。

原因：

- 云服务器不能录用户电脑上的腾讯会议/钉钉会议声音。
- 浏览器不能稳定检测本机会议进程。
- 浏览器录系统声音需要用户授权共享屏幕或标签页，体验和桌面端不同。

首版 Web 应优先实现：

- 登录。
- 用户配置。
- 上传录音文件。
- 后台转写。
- 生成纪要。
- 发送到用户自己的群机器人。

自动检测会议并录音留到后续“本地录音助手”阶段。

## 5. 推荐首轮任务

首轮不要直接做完整 SaaS，先做 Web 骨架和用户配置。

任务清单：

1. 新增 `src/MeetingMinutes.Web`，建议使用 ASP.NET Core Razor Pages 或 MVC。
2. 把 `MeetingMinutes.Web` 加入 `MeetingMinutes.sln`。
3. 引用：
   - `MeetingMinutes.Core`
   - `MeetingMinutes.Infrastructure`
4. 实现 Cookie 登录。
5. 先内置一个管理员账号，或用简单 SQLite 用户表。
6. 创建基础页面：
   - 登录页。
   - 首页。
   - 个人模型配置页。
   - 发送目标配置页。
7. 用户配置先保存到 SQLite 或本地 JSON，后续再迁移正式数据库。
8. 暂不实现音频上传、后台任务和发送流程。

首轮验收：

- Web 项目可以本地启动。
- 未登录访问业务页面会跳转登录。
- 登录后可以保存当前用户自己的 ASR/LLM/Webhook 配置。
- 不影响现有 WPF 项目构建、测试和发布。

## 6. 后续任务顺序

1. 音频上传和会议列表。
2. 后台任务队列。
3. ASR 转写复用现有 Provider。
4. LLM 生成纪要复用现有 Provider。
5. Word 导出复用现有生成逻辑。
6. Webhook 发送复用现有发送逻辑。
7. 管理员用户管理。
8. 公有云部署文档。
9. 内网部署文档。
10. 本地录音助手接入。

## 7. 需要优先阅读的文件

```text
docs/Web端开发计划.md
docs/使用手册.md
docs/联调与发布清单.md
docs/交接文档.md
src/MeetingMinutes.Core/Configuration/AppSettings.cs
src/MeetingMinutes.Core/Configuration/ConfigurationDiagnostics.cs
src/MeetingMinutes.Infrastructure/AI/OpenAiCompatibleAsrProvider.cs
src/MeetingMinutes.Infrastructure/AI/OpenAiCompatibleLlmProvider.cs
src/MeetingMinutes.Infrastructure/Delivery/WebhookSenders.cs
src/MeetingMinutes.Infrastructure/Storage/FileMeetingSessionStore.cs
```

## 8. 当前验证命令

运行测试：

```powershell
.\.dotnet\dotnet.exe test .\MeetingMinutes.sln --configuration Release --no-restore
```

Release 构建：

```powershell
.\.dotnet\dotnet.exe build .\MeetingMinutes.sln --configuration Release --no-restore
```

桌面端打包：

```powershell
powershell.exe -ExecutionPolicy Bypass -File .\scripts\dev.ps1 package
```

注意：如果当前 WPF 程序正在运行，Debug 或发布目录可能被锁定。遇到 DLL 被占用时，先关闭正在运行的 `MeetingMinutes.App.exe`。

## 9. 新窗口继续开发提示词

复制下面这段到新的 Codex 窗口：

```text
请继续开发 E:\project\会议记录_自动触发录音及生成 这个项目。

先阅读：
1. docs/Web端开发计划.md
2. docs/Web端交接文档.md
3. docs/使用手册.md
4. docs/联调与发布清单.md

目标：在当前解决方案中新增 Web 端项目，不要另起完全独立仓库，不要破坏现有 WPF 桌面端。

首轮开发范围：
1. 新增 src/MeetingMinutes.Web。
2. 使用 ASP.NET Core Razor Pages 或 MVC，优先选择实现简单、适合内网部署的方案。
3. 加入 MeetingMinutes.sln。
4. 引用 MeetingMinutes.Core 和 MeetingMinutes.Infrastructure。
5. 实现 Cookie 登录。
6. 先提供一个可配置的管理员账号或本地用户存储。
7. 实现登录页、首页、个人模型配置页、发送目标配置页。
8. 支持每个用户保存自己的 ASR、LLM、Webhook 配置。
9. 暂不做音频上传和后台任务，先把账号和配置闭环跑通。
10. 完成后运行 Release 构建和测试，确认现有 WPF 项目不受影响。

注意：
- Web 端不能直接实现桌面端那种自动检测腾讯会议/钉钉会议并录系统声音的能力；这个留给后续本地录音助手。
- 不要提交真实 API Key、Secret、Webhook token。
- 当前工作树可能已有未提交改动，不要 revert 用户或前序改动。
- 如果遇到 MeetingMinutes.App.exe 占用发布目录，先说明情况，再处理。
```

## 10. 给新窗口的开发建议

第一步先不要大改现有代码。

建议先执行：

```powershell
Get-ChildItem
Get-ChildItem .\src
Get-Content -Raw -Encoding UTF8 .\docs\Web端开发计划.md
Get-Content -Raw -Encoding UTF8 .\docs\Web端交接文档.md
```

然后再创建 Web 项目。