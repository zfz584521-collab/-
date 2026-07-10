# 会议纪要 Web 端开发计划

## 1. 目标

把当前 Windows 桌面版会议纪要工具扩展为 Web 平台，支持两种部署方式：

1. 公有云部署：部署到阿里云、腾讯云等云服务器，用户通过公网域名登录账号使用。
2. 公司内网部署：部署到公司服务器，局域网用户通过内网地址登录账号使用。

Web 端的核心能力：

- 用户账号登录。
- 每个用户独立配置 ASR、LLM、大模型参数和发送目标。
- 每个用户可配置不同的钉钉、飞书、企业微信 Webhook。
- 用户上传录音或在浏览器录音后生成会议纪要。
- 支持会议列表、纪要查看、Word 下载、发送记录、失败重试。
- 后续可接入本地录音助手，保留自动检测会议和自动录音能力。

## 2. 总体判断

建议在当前解决方案内继续开发，不要另起一个完全独立项目。

原因：

- 现有 `MeetingMinutes.Core` 已有会议、转写、纪要、发送等核心模型，可以复用。
- 现有 `MeetingMinutes.Infrastructure` 已有 ASR、LLM、Webhook、文件存储等实现，可以逐步服务化。
- 现有 `MeetingMinutes.App` 可继续作为桌面端，后续也可演进为本地录音助手。

推荐结构：

```text
src/MeetingMinutes.Core              核心模型和接口，继续复用
src/MeetingMinutes.Infrastructure    ASR、LLM、Webhook、文件/数据库/对象存储实现
src/MeetingMinutes.App               现有 WPF 桌面端，继续保留
src/MeetingMinutes.Web               新增 Web 端
src/MeetingMinutes.Worker            新增后台任务，处理转写、纪要生成、发送
tests/MeetingMinutes.Tests           继续覆盖核心逻辑
```

## 3. 关键产品边界

Web 端不能完全替代桌面端的本机录音能力。

浏览器限制：

- 云服务器不能直接录用户电脑上的会议声音。
- 浏览器不能稳定检测腾讯会议、钉钉会议进程。
- 浏览器录音主要依赖麦克风授权；系统声音通常需要用户手动共享屏幕或标签页。

因此产品分两阶段：

### 阶段 A：纯 Web 平台

用户登录网页后：

- 上传录音文件。
- 或在网页中手动录麦克风音频。
- 服务器负责 ASR、LLM、纪要生成和群机器人发送。

这是第一阶段优先实现的版本，适合公有云和内网部署。

### 阶段 B：Web 平台 + 本地录音助手

Web 平台负责：

- 账号和权限。
- 模型配置。
- 会议列表。
- 纪要管理。
- 发送目标。

本地录音助手负责：

- 检测腾讯会议/钉钉会议。
- 录制系统声音和麦克风。
- 登录用户账号。
- 上传录音到 Web 平台。

现有 WPF 程序可以逐步改造成该助手。

## 4. 技术选型建议

优先沿用 .NET 技术栈。

推荐：

- Web：ASP.NET Core MVC 或 Razor Pages。
- UI：先用服务端渲染页面，少量 JavaScript；后期再考虑前后端分离。
- 数据库：SQLite 起步，后续兼容 SQL Server、MySQL 或 PostgreSQL。
- 后台任务：先用 ASP.NET Core HostedService，后续再换 Hangfire、Quartz 或消息队列。
- 文件存储：本地磁盘起步，后续抽象 OSS/COS/MinIO。
- 登录认证：ASP.NET Core Cookie Authentication。

理由：

- 当前项目已经是 .NET。
- 先做服务端渲染能最快落地。
- 内网部署更简单。
- 公有云部署时也容易迁移。

## 5. 数据模型草案

首版至少需要这些表或实体：

```text
Users
- Id
- UserName
- PasswordHash
- DisplayName
- Role
- CreatedAt
- IsActive

UserModelSettings
- Id
- UserId
- AsrProvider
- AsrEndpoint
- AsrModel
- AsrApiKeyEncrypted
- LlmProvider
- LlmBaseUrl
- LlmModel
- LlmApiKeyEncrypted
- Temperature
- TimeoutSeconds

DeliveryTargets
- Id
- UserId
- Name
- Type
- WebhookUrlEncrypted
- SecretEncrypted
- Keyword
- Enabled

Meetings
- Id
- UserId
- Title
- Source
- Status
- CreatedAt
- StartedAt
- EndedAt
- AudioPath
- TranscriptPath
- MinutesMarkdownPath
- MinutesDocxPath
- ErrorMessage

DeliveryAttempts
- Id
- MeetingId
- TargetId
- Status
- Message
- CreatedAt
```

密钥字段不要明文保存，至少要做本机密钥或部署密钥加密。

## 6. 首版页面规划

### 6.1 登录页

- 用户名。
- 密码。
- 登录。
- 首版可由管理员预置账号，暂不开放注册。

### 6.2 首页 / 会议列表

- 当前用户的会议列表。
- 状态：已上传、转写中、纪要生成中、待发送、发送成功、失败。
- 新建会议 / 上传音频。
- 查看详情。

### 6.3 新建会议

- 会议标题。
- 音频文件上传。
- 是否生成后自动发送。
- 选择发送目标。

### 6.4 会议详情

- 会议基础信息。
- 转写文本。
- Markdown 纪要。
- 下载 Word。
- 发送纪要。
- 重转纪要。
- 重试失败发送。

### 6.5 个人配置

- ASR 配置。
- LLM 配置。
- Webhook 目标管理。
- 测试模型。
- 测试发送。

### 6.6 管理员页面

首版可简化：

- 用户列表。
- 新建用户。
- 禁用用户。
- 重置密码。

## 7. 后台任务流程

上传音频后：

```text
创建 Meeting
-> 保存音频文件
-> 创建后台任务
-> ASR 转写
-> 保存 transcript
-> LLM 生成 minutes.md
-> 生成 minutes.docx
-> 根据用户选择进入待发送或自动发送
-> 写入 DeliveryAttempts
```

任务失败时：

- Meeting.Status 标记为 Failed。
- ErrorMessage 保存脱敏错误。
- 页面显示失败原因。
- 支持重新执行。

## 8. 部署模式

### 8.1 公有云部署

适用：

- 阿里云 ECS。
- 腾讯云 CVM。
- 云数据库。
- OSS/COS 对象存储。

基本要求：

- HTTPS 域名。
- 防火墙只开放 80/443。
- 后台任务和 Web 可先部署在同一台机器。
- 密钥通过环境变量或服务器配置文件管理。

### 8.2 公司内网部署

适用：

- Windows Server 或 Linux 服务器。
- 内网 IP 或内部域名访问。
- 数据库可用 SQLite 或公司已有数据库。
- 文件可保存在服务器磁盘或 NAS。

注意：

- 内网用户也要登录账号。
- 不要把所有用户的大模型 Key 写到同一个配置文件。
- Webhook 出网能力取决于公司网络策略。

## 9. 里程碑

### M1：Web 骨架和登录

- 新增 `MeetingMinutes.Web`。
- 加入解决方案。
- 实现登录、退出。
- 实现管理员预置账号。
- 创建基础布局。

验收：

- 本地启动 Web。
- 用户可登录。
- 未登录不能访问会议页面。

### M2：数据库和用户配置

- 新增数据库实体。
- 支持用户模型配置。
- 支持用户 Webhook 目标配置。
- 支持测试模型和测试发送。

验收：

- 不同用户看到自己的配置。
- 不同用户可保存不同模型和发送目标。

### M3：上传音频和会议列表

- 上传音频文件。
- 创建会议记录。
- 展示会议列表和会议详情。
- 文件保存到用户隔离目录。

验收：

- 用户只能看到自己的会议。
- 上传后能在详情页看到音频和状态。

### M4：后台转写和纪要生成

- 接入现有 ASR、LLM、Word 生成逻辑。
- 后台异步处理。
- 页面轮询或刷新查看状态。

验收：

- 上传音频后自动生成 `minutes.md` 和 `minutes.docx`。
- 失败可看到原因。

### M5：发送和失败重试

- 用户选择发送目标。
- 发送到钉钉、飞书、企业微信。
- 保存发送记录。
- 支持失败重试。

验收：

- 不同用户发送到不同群。
- 发送结果可追踪。

### M6：部署包和运维文档

- 增加 Web 部署说明。
- 增加内网部署说明。
- 增加公有云部署说明。
- 增加备份和恢复说明。

验收：

- 新机器按文档可部署运行。

## 10. 首轮开发建议

第一轮只做 M1 + M2 的最小闭环：

1. 新增 `MeetingMinutes.Web`。
2. 加入解决方案。
3. 创建登录页和基础布局。
4. 创建内存或 SQLite 用户存储。
5. 实现当前用户的 ASR/LLM/Webhook 配置页面。
6. 暂不做音频上传和后台任务。

这样可以先把“多人账号 + 每人不同配置”的根打稳。

## 11. 风险和注意事项

- 不能假设 Web 端可以自动录制用户电脑系统声音。
- 多用户配置必须做用户隔离。
- API Key、Webhook Secret 不能明文展示。
- 上传音频可能很大，需要限制大小和格式。
- 公有云部署需要考虑 HTTPS、登录安全、文件访问权限。
- 内网部署需要考虑服务器磁盘容量和备份。
- 现有桌面端仍可能被会议室电脑使用，不要破坏当前 WPF 发布流程。