# 架构说明

Mochi 采用双项目分层结构：`Mochi.Core` 为无 UI 依赖的核心库，`Mochi.App` 为 WinUI 3 桌面客户端，通过 `Microsoft.Extensions.DependencyInjection`（与 `Abstractions` 同为 `11.0.1`）装配。

## 目录结构

```text
src/
  Mochi.Core/
    Diagnostics/            RollingFileLoggerProvider、TelemetryHost
    Domain/                 实体、枚举、AppEventBus、Cards（卡片编解码）
    Mcp/                    McpHost、McpJsonImporter
    Providers/              IProviderProtocol、ProviderClientFactory、ProviderModelFetcher、ProviderPresets
    Security/               SecretBox (DPAPI)、PathGuard、NetworkGuard (SSRF)
    Sessions/               AgentBuildContext、AgentBuilder、PromptComposer、SessionEngine（含 Branching / Cards 分部类）、SessionRuntimeContext、SessionTurnRunner、SessionExporter
    Storage/                AppPaths、Database、AttachmentStore、SettingKeys、SqliteUtil
      Repositories/         12 个 SQLite 仓储（设置、模型、工作区、对话、审批、规则、速记、笔记、待办、斜杠指令、子代理模板、MCP）
    Tools/                  FileTools、ShellTools、GitTools、WebTools、WebSearchClient、ISearchProvider、InternalDataTools、ClipboardAdapter、IClipboardService、ProcessExecutor、ToolAssembler、ToolCatalog、ToolPolicyEngine、ToolText
    ServiceCollectionExtensions.cs
  Mochi.App/
    Abstractions/           IDialogService、INavigationService、IUiDispatcher
    Common/                 ViewModelBase、Debouncer、AppUtilities
    Platform/               WinUiDispatcher、DialogService、ClipboardService、TrayService、AutostartService、NativeMethods
    Theme/                  PaletteDefinitions、ThemeService、SystemBrushOverrides、TextBoxHelper、Tokens.xaml、Styles.xaml
    Shell/                  MainWindow、NavigationService、CommandPalette、CommandPaletteViewModel
    Features/
      Shared/               ConversationShellViewModelBase
      Chat/                 ChatViewModel、ChatDraftStore、MarkdownRenderer、MessageRenderer、ChatView
      Daily/                DailyShellViewModel、DailyShellView、CapturesView(Model)、NotesView(Model)、TodosView(Model)
      Work/                 WorkShellViewModel、WorkShellView、FilesPanel(ViewModel)、BrowserPanel、AuditPanel(ViewModel)、ResizeThumb
      Overlay/              OverlayWindow、OverlayAskPane(ViewModel)、OverlayCapturePane(ViewModel)
      Settings/             SettingsShellView、SettingsUi
        Pages/              AppearancePage、OverlayStartupPage、ModelsPage(ViewModel)、SearchPage、McpPage(ViewModel)、TemplatesPage(ViewModel)、SlashCommandsPage(ViewModel)、WorkspaceRulesPage、ToolPoliciesPage、DataPage(ViewModel)
    Assets/                 Mochi.ico、Mochi-256.png 与 MSIX 磁贴/启动图
tests/
  Mochi.Core.Tests/         仓储与外键、安全边界、策略与装配、会话引擎与多审批、卡片与分支、工具与 MCP、回归用例
docs/
  brand/                    图标母版与宣传视觉备选资产
  images/                   README 预览截图
```

## 数据模型

数据库为 `mochi.db`（`PRAGMA user_version = 1`），每次打开连接启用 `PRAGMA foreign_keys = ON` 与 `PRAGMA busy_timeout = 5000`。

主要表：

- `workspaces`：工作区目录记录；删除时将关联 `conversations.workspace_id` 置空。
- `providers`：模型配置与 DPAPI 密文，`is_default` 在事务内维持唯一；删除时将关联 `conversations.provider_id` 与 `agent_templates.provider_id` 置空。
- `conversations`：模式（Daily / Work）、来源（Main / Overlay）、置顶、快照 JSON 与按对话存储的 `enabled_tool_groups_json`。
- `messages`、`turns`、`approvals`：外键级联随对话删除；`approvals` 记录工具名、风险等级、参数、决策与作用域，供审计面板读取。
- `captures`、`notes`、`todos`：日常数据存储，支持转义后的 `LIKE` 检索；对话检索按解码后的正文块匹配并支持跨行短语。
- `slash_commands`、`agent_templates`、`mcp_servers`、`tool_rules`、`settings`：指令、模板（支持可选 `provider_id` 覆盖）、MCP 服务、工具策略覆盖及键值设置。

备份通过 `VACUUM INTO` 写入同目录临时文件后再原子移动覆盖目标路径。启动时 `RecoverStreamingMessages` 将残留的 `Streaming` 消息置为 `Interrupted`，将挂起的 `Card` / `ApprovalRequest` 块及对应未决审批行标记为 `expired`（`Status = "done"`），并将运行中的工具调用置为 `interrupted`。

## 运行时、DI 与 MVVM

`AddMochiCore(dataRoot)` 注册数据库、安全组件、事件总线、全部仓储、`ToolPolicyEngine`、`ClipboardAdapter`、`McpHost`、`TelemetryHost` 与 `SessionEngine`。`AppHost` 在此基础上注册 `IUiDispatcher`、`IDialogService`、`INavigationService`、`ThemeService` 与平台适配器。

`Mochi.App` 中各 ViewModel 继承 `ViewModelBase`（基于 `CommunityToolkit.Mvvm.ObservableObject`）且不依赖 WinUI 控件类型；后台事件通过 `AppEventBus` 发布并经 `IUiDispatcher` 切回 UI 线程。对话视图在异步操作前捕获目标 `conversationId`，避免切换对话后串写状态或附件。

## 安全边界

- `SecretBox`：使用 Windows DPAPI `CurrentUser` 作用域加密模型 API Key、搜索 API Key 与 MCP 请求头/环境变量；解密失败时返回明确错误，切换 MCP 启用状态仅更新 `enabled` 列而不覆盖密文。
- `PathGuard`：通过 `FindFirstFileW` 读取 NTFS 重解析点标签，仅对 `SYMLINK` / `MOUNT_POINT` 解析链接目标并配合 `GetFinalPathNameByHandleW` 计算真实路径；云端按需占位符可直接放行至真实路径校验；禁止将磁盘根目录、应用数据目录及其上级/子目录设为默认工作目录或加入白名单。
- `NetworkGuard` 与 `WebTools`：公网 `web_fetch` 禁用代理并经 `ConnectCallback` 阻断环回、私网、CGNAT、链路本地、IPv4-compatible IPv6、Teredo、Benchmarking、ORCHID、文档段、ULA 与多播地址；仅读取文本类 `Content-Type` 并按响应 `CharSet` 解码。浏览器面板、MCP HTTP 端点、模型 Base URL、OTLP 端点与 Markdown 超链接放行 `http://` 与 `https://`。
- 工具策略与审批：`ToolCatalog` 为内置工具标注分类、工具组与风险等级（Low / Medium / High）。`ToolAssembler` 按模式、对话工具组与 `Deny` 规则过滤工具；`show_card` 外的工具包装为 `ApprovalRequiredAIFunction`。单条消息存在多个待审批项时，`ResolveApprovalAsync` 等待全部同级待审批项决策完成后再合并恢复回合；构建失败、取消、回滚或分叉均会将未决审批与卡片置为过期，防止锁死对话。
- `McpHost`：并发连接失败或取消时释放未提交的客户端；释放宿主时取消延迟销毁令牌以立即回收子进程与连接。

## 主题系统

`PaletteDefinitions` 定义中性石墨、麻薯粉与原生 WinUI 3 三套配色各自的双模色板。`ThemeService` 通过两层机制切换：

1. 应用级 `Mochi*Brush` 与渐变画刷通过原地修改 `Color` / `GradientStops` 更新（中性石墨与原生 WinUI 3 的渐变层全透明以透出 Mica；麻薯粉保留渐变与光晕层）。
2. 中性石墨与麻薯粉通过增删 `SystemBrushOverrides` 资源字典覆写原生 WinUI 3 控件画刷（保持原生模板、圆角与 `Segoe UI` 默认字体）；切到原生 WinUI 3 时移除覆写字典，通过轻切根元素与已打开弹出层的 `RequestedTheme` 触发 `{ThemeResource}` 重算，无需重建窗口。
