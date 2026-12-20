# 架构说明

Mochi 采用分层结构，分为 `Mochi.Core`（无 UI 依赖的核心库）与 `Mochi.App`（WinUI 3 桌面客户端），两者通过 `Microsoft.Extensions.DependencyInjection` 装配。

## 目录结构

```text
src/
  Mochi.Core/
    Domain/                 枚举、实体、事件总线、交互卡片编解码
    Security/               SecretBox (DPAPI)、PathGuard、NetworkGuard (SSRF)
    Storage/                AppPaths、Database、AttachmentStore、McpJsonImporter
      Repositories/         12 个 SQLite 仓储（设置、模型、工作区、对话、审批、规则、速记、笔记、待办、斜杠指令、子代理模板、MCP）
    Tools/                  文件、Shell、Git、网页抓取、联网搜索、内部数据、MCP 宿主、剪贴板与工具装配
    AI/                     ProviderClientFactory、ToolCatalog、ToolPolicyEngine、AgentBuilder、PromptComposer、SessionEngine、SessionExporter、TelemetryHost
    ServiceCollectionExtensions.cs
  Mochi.App/
    Theme/                  PaletteDefinitions、ThemeService、Tokens.xaml、Styles.xaml
    Services/               AppHost、NavigationService、DialogService、TrayService、AutostartService、AppUtilities
    Shell/                  MainWindow、OverlayWindow、CommandPalette
    Features/
      Chat/                 ChatViewModel、ChatDraftStore、MarkdownRenderer、MessageRenderer、ChatView
      Daily/                DailyShellViewModel、DailyShellView、CapturesView、NotesView、TodosView
      Work/                 WorkShellViewModel、WorkShellView、FilesPanel、BrowserPanel、AuditPanel
      Settings/             SettingsShellView、SettingsUi 与 10 个设置页
tests/
  Mochi.Core.Tests/         仓储与外键、安全边界、策略与装配、会话引擎、卡片与分支、工具与 MCP 单元测试
```

## 数据模型

数据库为 `%LOCALAPPDATA%\Mochi\mochi.db`（`PRAGMA user_version = 1`），每次打开连接启用 `PRAGMA foreign_keys = ON` 与 `PRAGMA busy_timeout = 5000`。

主要表：

- `workspaces`：工作区目录记录；删除时将关联 `conversations.workspace_id` 置空。
- `providers`：模型配置与 DPAPI 密文，`is_default` 在事务内维持唯一；删除时将关联 `conversations.provider_id` 与 `agent_templates.provider_id` 置空。
- `conversations`：模式（Daily / Work）、来源（Main / Overlay）、置顶、快照 JSON 与按对话存储的 `enabled_tool_groups_json`。
- `messages`、`turns`、`approvals`：外键级联随对话删除；`approvals` 记录工具名、风险等级、参数、决策与作用域，供审计面板读取。
- `captures`、`notes`、`todos`：日常数据存储，支持转义后的 `LIKE` 模糊检索。
- `slash_commands`、`agent_templates`、`mcp_servers`、`tool_rules`、`settings`：指令、模板（含可选 `provider_id` 覆盖）、MCP 服务、工具策略覆盖及键值设置。

备份通过 `VACUUM INTO` 写入同目录临时文件后再原子移动覆盖目标路径。启动时 `RecoverStreamingMessages` 将残留的 `Streaming` 消息置为 `Interrupted`，同时把挂起卡片置为 `expired`、运行中工具调用置为 `interrupted`。

## 运行时与 DI

`AddMochiCore(dataRoot)` 注册数据库、安全组件、事件总线、全部仓储、`ToolPolicyEngine`、`ClipboardAdapter`、`McpHost`、`TelemetryHost` 与 `SessionEngine`。`AppHost` 在此基础上注册 `ThemeService`、`NavigationService` 与 `DialogService`，负责初始化数据库、写入内置指令与默认子代理模板（受 `templatesSeeded` 标记控制）、恢复异常中断消息并在后台刷新 MCP 连接。

`Mochi.App` 中对话与双模式壳层使用 `CommunityToolkit.Mvvm` 的 `ObservableObject` 管理状态，页面与服务通过 `AppEventBus` 接收对话、数据、Harness 状态与审计更新事件。

## 安全边界

- `SecretBox`：使用 Windows DPAPI `CurrentUser` 作用域加密模型 API Key、搜索 API Key 及 MCP 凭据；解密失败时通过 `TryUnprotect` 返回明确错误。
- `PathGuard`：结合符号链接解析与 `GetFinalPathNameByHandleW` 计算真实路径；悬空链接或无法解析的路径按失败关闭处理；禁止将磁盘根目录或数据根目录加入白名单。
- `NetworkGuard`：网页抓取连接回调阻断环回、私网、CGNAT、链路本地、保留段及 IPv6 ULA/多播地址；浏览器、MCP HTTP 端点、模型 Base URL、OTLP 端点与 Markdown 链接均仅放行 `http://` 与 `https://`。
- 工具策略与审批：`ToolCatalog` 为全部内置工具标注分类、工具组与风险等级（Low / Medium / High）。`ToolAssembler` 按模式、当前对话启用工具组与 `Deny` 规则过滤暴露工具；非 `show_card` 工具统一包装为 `ApprovalRequiredAIFunction`，由 `AutoApprovalRules` 调用 `ToolPolicyEngine.ShouldAutoApprove` 判定自动放行或挂起审批。
- 审批原子性：`ResolveApprovalAsync` 先完成代理构建与快照反序列化，再写入策略覆盖、审批决策与消息状态，避免构建失败污染审批状态。

## 主题系统

`PaletteDefinitions` 维护中性石墨（默认）与麻薯粉两套配色各自的浅色与深色色板。`ThemeService` 在启动与切换时原地修改资源字典中的 `SolidColorBrush.Color`，同步更新主窗口与悬浮窗的 `RequestedTheme` 及标题栏按钮前景色，无需重建视图。
