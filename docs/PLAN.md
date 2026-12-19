# Mochi（麻薯）桌面 Harness 实现计划

> 依据：本次 grill 的 35 轮问答，以及 2026-12-19 对仓库、本机工具链、Microsoft Agent Framework 1.29 与 Windows App SDK 2.7.2 的核对。

## 0. 事实核对

- 仓库 `truebigsand/Mochi` 目前只有 README（1 个提交）；工作区 `SAST-WoC` 只有需求文档；代码尚未开始。
- 本机是 Windows 11（10.0.26300）、.NET SDK 10.0.301、VS Enterprise 2026 18.7。VS 已装 Windows App SDK C# 组件（`Microsoft.VisualStudio.Component.WindowsAppSdkSupport.CSharp`、`Microsoft.WindowsAppSDK.Cs.Dev17`）和 WinUI 单项目 MSIX 模板（`WinUI.Desktop.Cs.SingleProjectPackagedApp` 等）。之前“缺 WinUI 工作负载”的判断不成立；阶段 0 实测构建，若确实缺组件再按已获授权安装。`dotnet new` 里没有 WinUI 模板，工程以已安装的 VS 模板为基线创建。
- 依赖版本：Windows App SDK 2.7.2（稳定）、.NET 10、`Microsoft.Agents.AI` / `.Harness` / `.OpenAI` / `.Anthropic` 1.29.0、`Microsoft.Extensions.AI` 11.1.0、`Microsoft.Data.Sqlite` 11.0.1、Markdig 1.6.0、`ModelContextProtocol` 2.5.0、WebView2 稳定版、xUnit 2.9.3。
- MAF 关键能力已确认：HarnessAgent 自带 todo、计划/执行模式、技能、审批、压缩、OTel 等，并有对应 Disable/替换开关；会话可用 `SerializeSession` / `DeserializeSessionAsync` 跨进程恢复；其余能力通过自研 `IChatClient` 提供方与 AIFunction 工具补齐。

## 1. 目标与完成标准

三个目标并列，不按时间裁剪：WoC 文档逐项达标、个人可长期使用的桌面 Harness、MAF 技术深度（裁剪与组合、审批、会话序列化、可讲清）。

完成定义：

- 日常模式、工作模式、桌宠轻量三个入口可用；首次启动显示模式首页，之后恢复上次状态；主窗口关闭等于进托盘，桌宠常驻。
- 对话流式输出、可中断、多轮、工具调用与审批（本次 / 本会话 / 始终 / 拒绝）、历史持久化、搜索、删除、导出 Markdown、Undo / Fork。
- 碎片收件箱、笔记 / 产物、待办完整闭环；支持跨条目聚合总结（如「总结今天的记录」）。
- 工作模式具备工作区、文件读写编辑、Shell、Git、联网搜索 / 抓取、MCP、技能、子代理、todo / 计划模式、工具轨迹、文件与浏览器面板。
- 桌宠为简洁图标 + 状态文字，支持拖拽、位置记忆、托盘、全局快捷键、拖放收录、轻量对话（隐藏轨迹、审批照常），与日常会话互通。
- 输入框支持附件（图片多模态、文本内联）、`/` 指令、`@` 引用、发送键可配置；支持卡片化输出。
- 多模型配置：OpenAI 兼容、Azure OpenAI、Anthropic、Gemini、Ollama 可配置与切换，API Key 经 DPAPI 加密存放。
- 双发布形态：绿色版 zip + MSIX；CI 构建并在 Release 挂附件；中文 README / docs，含截图 / GIF。
- Core 层 xUnit 全绿；手动验收清单逐项通过。

## 2. 已确认决策（grill 纪要）

- 定位与交付：三目标并列，不看时间；计划写入 `docs/PLAN.md`；按阶段实现，每阶段可构建可验收；直接 commit / push 到 main，每个任务单元一个提交；配 CI + Release；中文界面、中文 README / docs。
- 入口与生命周期：首次启动显示模式选择首页（日常 / 工作），之后恢复上次页面、窗口位置和显隐；主窗口关闭进托盘，桌宠常驻，托盘退出才真正退出；开机自启默认关；桌宠与模式无关。
- 会话：全部会话落 SQLite（含桌宠会话）；工作区绑定本地目录，会话可不绑工作区；**轻量会话就是日常模式的会话**，主界面互通、可继续；日常会话可在工作模式打开继续；不做「投递」动作，也不做独立轻量会话列表。
- 工具边界：日常 / 桌宠 = 应用内数据工具 + 剪贴板 + 文件读 / 写 / 编辑 + Shell + web_fetch + 卡片 + 时间；工作模式在此基础上加 Git、MCP、技能、子代理 / 后台代理、联网搜索（含可选服务端搜索）、Harness todo / 计划模式、OTel。只保留文件管理器与浏览器面板，不做终端面板。
- 权限：只读自动放行；写 / 系统操作逐个确认；审批粒度 本次 / 本会话 / 始终（写入设置）/ 拒绝；审批留有可追溯日志；文件根为会话工作区（或默认工作目录）加全局白名单。
- 模型：多家都要——OpenAI 兼容（DeepSeek、通义、Kimi、智谱、OpenRouter、Ollama 兼容端点等）、Azure OpenAI、Anthropic、Gemini、Ollama 原生；设置里维护多个配置，默认模型与当前会话模型可切换。
- MAF 用法：HarnessAgent + 定向裁剪。保留 todo、模式、技能、审批、压缩、OTel；关闭默认文件记忆与无条件 hosted web search；文件访问和 Shell 走自研工具，统一审批；子代理优先用 MAF 后台代理，若 1.29 的 API 控制不住则自研 runner，对外行为不变。
- 应用内数据：碎片收件箱、笔记 / 产物、待办三件套 + 会话；AI 可跨条目检索汇总；笔记与产物可编辑、导出 md；搜索用 SQL LIKE（对中文友好）。
- 轻量 / 桌宠：常驻桌宠（简洁图标 + 待机 / 思考 / 完成 / 待审批 / 出错状态文字），左键展开对话框、双击打开日常主界面、右键菜单、拖拽移动并记忆位置；对话框是完整 Agent（含 Shell、文件编辑），但隐藏工具轨迹与细节，审批在对话内以紧凑确认条出现；同进程。
- 输入与进阶：附件粘贴 / 拖拽、`/` 快捷指令、`@` 引用、发送快捷键可配置与输入引导；卡片化输出、Fork + Undo、子代理 / 后台代理 + Agent 模板、文件管理器 + 浏览器面板。
- 视觉：中文 UI，跟随系统明暗，Mica 背景与无边框圆角标题栏，奶油白 / 淡粉 / 焦糖品牌色；顶部 AppBar 集成导航与日常/工作双状态切换，桌宠使用简洁图标。
- 发布：仅 Windows 11，.NET 10，Windows App SDK 2.7.2，x64；同时发 unpackaged self-contained 绿色版和 MSIX；不用 AOT（规避已知 MSIX+AOT 启动问题）。
- 验收：Core xUnit 测试 + 手动验收清单 + README / docs 截图与 GIF。

## 3. 产品形态与关键流程

### 3.1 入口、窗口与启动

- `MainWindow` 一个窗口承载：首页（模式选择）、日常布局、工作布局、设置页；`PetWindow` 是独立的无边框置顶窗口。托盘图标 + 全局快捷键（默认 `Ctrl+Alt+M`，可改）。
- 单实例（命名 Mutex + 命名管道，二次启动唤起已有主窗口）；首次启动显示首页；之后恢复上次页面 / 模式、主窗口位置大小和显隐；桌宠位置记忆并按多显示器范围校正。
- 主窗口关闭 = 隐藏到托盘；托盘或菜单「退出」才结束进程；退出时取消进行中的运行、保存状态。
- 首页：日常 / 工作两张入口卡片 + 各自最近会话 + 设置；桌宠同时出现。

### 3.2 日常模式（默认、随手布局）

- 左侧：新对话；会话列表（包含桌宠来源的普通日常会话，用小图标标注）；记录（碎片）、笔记、待办分区；底部切换首页 / 工作与设置。
- 对话：原生 XAML 渲染 Markdown（段落、标题、列表、任务列表、引用、代码块带语言标签与复制、轻量高亮、表格、链接）；工具轨迹默认折叠为「调用了 N 个工具」可展开；审批条、卡片、附件、错误、中止状态；流式输出与停止；同一会话单飞（同一会话在桌宠与主窗口同时打开时共享状态，另一面只读等待）。
- 输入框：多行输入、发送键可配置（默认 Enter 发送 / Ctrl+Enter 换行）、附件粘贴 / 拖拽（图片多模态、文本内联、其他文件存为附件并把路径给模型）、`/` 指令菜单、`@` 引用（会话 / 笔记 / 待办 / 碎片 / 工作区文件）、模型切换、发送 / 停止、空输入的引导提示。
- 记录（碎片）：手动新增、桌宠拖放收录、从剪贴板记一条、AI 工具写入；显示来源、时间、标签；可编辑、删除、按标签筛选，一键生成总结。
- 笔记 / 产物：列表、编辑与预览、标签筛选、导出 `.md`、删除。
- 待办：列表、新建、编辑、完成 / 取消完成、删除、关联来源会话。
- 全局搜索：跨会话、笔记、碎片、待办的关键词搜索与跳转。

### 3.3 工作模式（工作台）

- 左侧：首页 / 日常切换；工作区选择与管理（添加本地目录）；当前工作区的会话列表；「日常会话」入口（可在工作模式打开日常会话，必要时绑定工作区）；设置。
- 主区：对话，显示完整工具轨迹、Harness todo 列表、计划 / 执行模式指示、技能与子代理任务、审批条、卡片；右侧面板两个页签——文件（工作区目录树 + 文本 / 图片预览 + 在资源管理器打开）与浏览器（WebView2 + 地址栏）。
- 新建工作会话默认绑定当前工作区；工作会话的文件 / Shell 工具根目录 = 工作区目录。
- 不做终端面板；Shell 由 Agent 工具执行，命令与输出进入工具轨迹。

### 3.4 桌宠 / 轻量模式

- 窗口：无边框、始终置顶（可切换）、不进任务栏与 Alt-Tab；折叠态为圆形图标（窗口用 `SetWindowRgn` 做圆形 / 圆角矩形塑形），展开态为圆角卡片对话框；状态文字（待机、思考、完成、待审批、出错）；左键单击切换展开 / 收起（移动超过阈值算拖拽），头部图标与右上角箭头都可收起，双击打开日常主界面，右键菜单：打开日常主界面、打开工作模式、新建对话、置顶开关、隐藏桌宠、设置、退出；拖放文本 / 文件到桌宠保存为碎片（文件存附件）并给提示。
- 对话框：显示当前轻量会话（上次的桌宠会话；没有就新建日常会话，Origin = Pet）；流式回答；隐藏工具调用、文件 diff、todo 等细节；审批以紧凑确认条出现（工具名 + 命令 / 路径摘要 + 允许一次 / 本会话 / 始终 / 拒绝）；停止、新对话、在主窗口打开（切到日常布局并打开该会话）。
- 托盘菜单：显示 / 隐藏桌宠、打开日常、打开工作、设置、退出；全局快捷键切换桌宠对话框显隐（桌宠隐藏时先显示）。
- 与主窗口实时同步：同进程事件总线广播会话事件；会话级锁防止两端同时发送。

## 4. 技术架构

### 4.1 工程布局

- 将仓库 clone 到 `C:\Users\tzf\Desktop\SAST-WoC\Mochi`（仓库根，演示文档留在仓库外）。
- `Mochi.sln`：
  - `src/Mochi.Core`（`net10.0-windows`，不引用 WinUI）：数据、设置、Provider、HarnessAgent 组合、工具、审批策略、会话运行时、搜索、事件。
  - `src/Mochi.App`（WinUI 3，单项目 MSIX，`net10.0-windows10.0.26100.0`，x64）：页面与控件、Markdown 渲染、托盘 / 快捷键 / 剪贴板 / 单实例、WebView2。
  - `tests/Mochi.Core.Tests`（xUnit，`net10.0-windows`）。
  - `scripts/`（`package.ps1` 生成 zip 与 MSIX、`release.ps1`）、`docs/`、`.github/workflows/`。
- 依赖保持最少：上列 MAF / MEAI、WindowsAppSDK 2.7.2、Microsoft.Data.Sqlite、Markdig、WebView2、xUnit。不引入 MVVM 框架、DI 容器或额外抽象层；视图用代码后置 + 简单 `INotifyPropertyChanged`；C# 新文件用文件范围命名空间。

### 4.2 Core 层（具体类，不做无谓接口抽象）

- `MochiDb`：SQLite（WAL）+ `PRAGMA user_version` 迁移；数据库 `%LOCALAPPDATA%\Mochi\mochi.db`，附件 `%LOCALAPPDATA%\Mochi\attachments\`，技能 `%LOCALAPPDATA%\Mochi\skills\`。
- `SettingsService`：Provider 配置、工具策略、白名单目录、默认工作目录（默认 `%USERPROFILE%\Documents\Mochi`）、搜索配置、MCP、技能目录、模板、斜杠命令、桌宠 / 启动 / 快捷键、上次窗口状态。API Key 用 DPAPI（CurrentUser）加密后存 SQLite。
- `ProviderFactory`：产出 `IChatClient`。OpenAI 兼容（OpenAI SDK 自定义 Endpoint，覆盖 DeepSeek、通义、Kimi、智谱、OpenRouter 与 Ollama 兼容端点）；Azure OpenAI（AzureOpenAIClient）；Anthropic（`Microsoft.Agents.AI.Anthropic` + Anthropic SDK，实现时核对其 `IChatClient` 扩展）；Gemini（Google.GenAI 的 `IChatClient` 适配器，若包不可用则走 OpenAI 兼容端点并记录）；Ollama 原生（OllamaSharp，原生实现 `IChatClient`）。每个配置含名称、类型、端点、Key、模型 / 部署名、是否启用服务端联网搜索；设置页带常用预设与「测试连接」。
- `AgentFactory`：按（模式、模型配置、会话上下文）创建 HarnessAgent。
  - 保留：todo、计划 / 执行模式（仅工作模式向模型与 UI 暴露）、Agent Skills、审批、自动压缩（配置 MaxContextWindowTokens / MaxOutputTokens）、OTel、每服务调用历史持久化。关闭：默认文件记忆（`DisableFileMemory`）、默认 HostedWebSearch（仅工作模式且该配置开启时启用）；不使用框架内建 FileAccessProvider 与 LoopAgent。
  - 工具用 `AIFunctionFactory.Create` 按会话构造（带 sessionId、工作区根、模式、表面）；有副作用工具包 `ApprovalRequiredAIFunction`，只读自动。
  - 历史全部本地持有，不交给服务端；用 HarnessAgent 默认 InMemoryChatHistoryProvider + 会话序列化。每轮结束与审批暂停时调用 `agent.SerializeSession` 存快照；恢复用 `DeserializeSessionAsync`。切换模型 / 重建 agent 后仍恢复同一会话；若跨提供方恢复不兼容，则从应用消息重建本地历史并在界面提示。
  - 子代理：优先使用 `HarnessAgentOptions.BackgroundAgents`（1.29 中属实验能力，阶段 5 先验证其审批、取消、持久化）；不满足则改用 `SubAgentRunner`（同一 AgentFactory 创建子代理，工具 `subagent_run` / `subagent_status` / `subagent_result`，后台 Task + 事件回传）。对外行为一致：模板、后台执行、结果回传、审批透传、子会话落库。
- `ChatRunner` / `SessionService`：加载会话与快照 → 构建 agent → `RunStreamingAsync` → 消费事件（文本增量、工具调用 / 结果、审批请求、usage）→ 写消息块、触发广播。会话级锁；取消走 CancellationToken 并标记中止；审批用 TaskCompletionSource 暂停，等待界面决策后回传；范围：本次 / 本会话 / 始终（持久化到工具策略）/ 拒绝；全部写审批日志。自动标题取首条用户消息前 24 字，可改名。
- `SessionEventBus`：事件包括 TextDelta、BlockAdded / Updated、ApprovalRequested / Resolved、CardRequested / Answered、TodoUpdated、ModeChanged、SubAgentEvent、TitleChanged、TurnStarted / Completed、Failed、Stopped，广播给所有显示该会话的界面。
- Undo / Fork：`turns` 表记录每轮结束时的 AgentSession 快照。Undo = 回到某条用户消息之前，删除其后的消息与快照，文本放回输入框；重新生成 = 恢复上一轮末快照后重发最后一条输入；Fork = 从某条消息分叉为新会话，复制到该分界点的消息并恢复对应快照（只在已完成轮次边界分叉）；操作需确认。
- 权限 / 路径 `PathPolicy`：解析真实路径与允许根（会话工作区，否则默认工作目录；全局白名单可加）。根外读取也弹确认，加入白名单后可自动；写入、编辑、删除、移动、Shell、剪贴板读写、MCP 远端调用默认询问；只读文件、查询、搜索、取网页自动；设置页可按工具改 Allow / Ask / Deny。Shell 无真沙箱：审批命令内容，cwd 为根，超时与取消时终止进程树，输出截断；文档写明这一边界。Agent 不提供删除会话与工作区的工具。
- 搜索：会话标题 / 消息、笔记、碎片、待办用 SQL LIKE（中文友好），按时间排序，可跳转。
- 斜杠命令：内置「总结今天的记录」「整理今天的待办」「生成周复盘」等；用户可增删改（名称、描述、prompt）；选中后把 prompt 文本插入输入框，由用户发送。`@` 引用在发送时解析为上下文块（有长度上限），并把快照存入消息元数据。
- 卡片：`show_card` 工具，参数为标题 + 问题列表（单选、多选、确认；选项含 label / description）；界面把卡片渲染为 XAML 控件，作答后作为工具结果返回并继续本轮；卡片与答案落库；应用退出时未完成的轮次标记中断。
- 附件：图片作为多模态内容发送；文本类文件（限大小）内联为文本附件；其他文件存附件目录并把路径提示给模型；附件落盘 `attachments\<session>\<id>`；消息可回看标签。

### 4.3 App 层

- 启动与生命周期：`App.xaml.cs` 初始化数据库、设置、单实例、托盘、全局快捷键、桌宠与主窗口；保存窗口位置 / 状态；主窗口用 Mica + 扩展标题栏；主题跟随系统。
- 页面：MainWindow 内的 HomePage、DailyPage、WorkPage、SettingsPage；PetWindow（无边框置顶、塑形、状态文字、拖放、右键菜单）。设置页覆盖：模型配置、工具权限、搜索、工作区与白名单、MCP、技能、Agent 模板、斜杠命令、桌宠 / 快捷键 / 启动、数据（打开目录、导出、清理）。
- 控件：`MarkdownView`（Markdig AST → XAML 块；流式时节流重渲染当前消息；代码块等宽字体、复制按钮、简易高亮；表格横向滚动；链接交给系统浏览器）；`Composer`（多行、附件、`/`、`@`、模型选择、发送 / 停止）；`MessageList`（ItemsRepeater 虚拟化与自动滚动）；`ApprovalBar`；`CardView`；`ToolTrace`（可折叠）；`TodoPanel`；侧栏组件。
- Markdown 范围：不支持公式、Mermaid、内嵌 HTML；图片显示本地附件与外链图（失败占位）。
- 系统集成：托盘用 `Shell_NotifyIcon`（P/Invoke）；全局热键用 `RegisterHotKey`；剪贴板用 WinRT / Win32；文件夹与文件选择器；开机自启用 HKCU Run；浏览器面板用 WebView2。
- 发布：单项目 MSIX 配置 + 同一工程以 `WindowsPackageType=None` self-contained 生成绿色版；`scripts/package.ps1` 产出 `Mochi-win-x64.zip` 与 `Mochi.msix`（本机自签证书，仓库只放公开 `.cer`，安装说明进 README）；关闭 AOT。

## 5. 数据模型（SQLite）

- `workspaces`(Id, Name, RootPath, CreatedAt)
- `sessions`(Id, Title, Origin[daily/work/pet], WorkspaceId?, CreatedAt, UpdatedAt, LastModelProfileId?, Pinned)
- `turns`(Id, SessionId, UserMessageSeq, CompletedAt, SnapshotJson) —— 每轮末 AgentSession 快照。
- `messages`(Id, SessionId, Seq, Role, BlocksJson, Status[complete/streaming/interrupted/failed], CreatedAt, ModelProfileId?, MetaJson) —— 块类型：text、tool_call、tool_result、approval_request、approval_response、card、attachment、error。
- `approvals`(Id, SessionId, MessageId?, ToolName, ArgsJson, Decision[allow_once/allow_session/always/deny], CreatedAt, ResultSummary?)
- `fragments`(Id, Source[manual/drop/clipboard/agent], Text, FileRef?, Tags, CreatedAt, UpdatedAt)
- `notes`(Id, Title, ContentMd, Tags, SourceSessionId?, CreatedAt, UpdatedAt)
- `todos`(Id, Title, Notes?, Status, DueDate?, Tags?, SourceSessionId?, CreatedAt, CompletedAt?)
- `agent_templates`(Id, Name, Description, Instructions, ToolCategories, ModelProfileId?, CreatedAt, UpdatedAt)
- `slash_commands`(Id, Name, Description, Prompt, Builtin, CreatedAt, UpdatedAt)
- `provider_profiles`(Id, Name, Kind, BaseUrl, ApiKeyProtected, Model, ExtraJson, HostedSearch, CreatedAt, UpdatedAt)
- `tool_policies`(ToolName PK, Policy[allow/ask/deny], UpdatedAt) —— 默认策略在代码里，表里只存覆盖。
- `mcp_servers`(Id, Name, Transport[stdio/http], Command, ArgsJson, Url, HeadersProtectedJson, EnvProtectedJson, Enabled, AutoAllowToolsJson?, CreatedAt)
- `settings`(Key PK, ValueJson) —— 默认模型配置、默认工作目录、白名单、搜索配置（key 加密）、桌宠 / 快捷键 / 启动 / 上次窗口状态等。
- `subagent_tasks`(Id, SessionId, TemplateName, Task, Status, Result, CreatedAt, CompletedAt) —— 自研 runner 或 MAF 后台任务在 UI 的列表镜像。
- 迁移用幂等 CREATE 语句 + `PRAGMA user_version`，不引入 EF。

## 6. 工具清单与默认审批

| 工具 | 可用模式 | 默认策略 |
| --- | --- | --- |
| `mochi_search`、笔记 / 待办 / 碎片 / 会话的查询与读取、`get_current_time` | 日常、工作 | 自动 |
| 笔记 / 待办 / 碎片的新建、修改、删除 | 日常、工作 | 询问 |
| `clipboard_read`、`clipboard_write` | 日常、工作 | 询问 |
| `show_card` | 日常、工作 | 自动（本身就是向用户提问） |
| `list_dir`、`glob`、`grep`、`read_file` | 日常、工作 | 允许根内自动；越界询问 |
| `write_file`、`replace_in_file`、`delete_path`、`move_path` | 日常、工作 | 询问 |
| `run_shell` | 日常、工作 | 询问 |
| `web_fetch` | 日常、工作 | 自动 |
| `web_search`（自建搜索 API） | 仅工作 | 自动（配置后出现） |
| 服务端联网搜索（HostedWebSearchTool） | 仅工作 | 配置开启时启用 |
| Git：`git_status`、`git_diff`、`git_log` | 仅工作 | 自动 |
| Git：`git_add`、`git_commit`、`git_checkout`、`git_branch_create` | 仅工作 | 询问 |
| MCP 工具（`mcp__<server>__<tool>`） | 仅工作 | 询问（可按服务器设自动允许） |
| 子代理：`subagent_run` 等 | 仅工作 | 自动（子工具各自审批） |
| Harness 内置 todo、模式切换 | 仅工作 | 框架默认 |

- 说明：写操作全部默认询问，应用内笔记 / 待办 / 碎片的新建与修改也在内；熟悉后可在设置里逐工具改为自动，或在审批条选「始终允许」。审批条同时提供本会话允许。
- 技能（Agent Skills）本身不是工具，由框架从应用数据目录与工作区的技能目录发现；技能脚本执行走 `run_shell` 审批。
- 文件工具默认根：工作会话取工作区；日常会话取设置里的默认工作目录；可访问根由白名单扩充。

## 7. 实施阶段与验收

每阶段结束都要：可构建、该阶段测试通过、对应手动验收项通过、一个或多个提交推到 main。设置页随功能逐步补齐，不在单独阶段重做。

1. **阶段 0 — 仓库与工具链实测**：clone 仓库到 `SAST-WoC\Mochi`；用已装 VS 模板建 `Mochi.sln` 与最小 WinUI 应用；固定包版本；`.gitignore`、`Directory.Build.props`、MIT `LICENSE`、README 骨架、`docs/PLAN.md`；实测 unpackaged 构建运行与单项目 MSIX 构建。验收：`dotnet build` / MSBuild 通过，空白窗口能启动，绿色版与 MSIX 各产出一次；push 成功。若缺组件，按已授权用 VS Installer 安装并记录。
2. **阶段 1 — Core 基础与 Agent 运行**：数据库与会话 / 消息 / 审批 / 设置存储；DPAPI；ProviderFactory（先 OpenAI 兼容 + 测试用 fake）；AgentFactory 的 HarnessAgent 组合；ChatRunner 事件流（文本、工具、审批、取消、错误）；快照恢复；工具策略与日志；slash / 模板 / MCP 等表结构先建好。验收：xUnit 覆盖流式文本、工具调用 + 四种审批决策、拒绝、取消、重启恢复、模型切换重建；无 UI 可跑通一轮带审批的脚本化对话。
3. **阶段 2 — 日常模式主界面**：MainWindow 外壳、首页、日常布局、会话 CRUD / 搜索 / 自动标题、MarkdownView、流式、折叠工具轨迹、审批条、错误与停止、模型切换、首页恢复上次状态。验收：真实 provider 下逐项手动走通并记录；测试保持全绿。
4. **阶段 3 — Mochi 数据闭环**：碎片 / 笔记 / 待办页面与工具、标签与筛选、从剪贴板记一条、总结类斜杠命令、导出 md、`@` 引用、斜杠指令管理、附件（图片 / 文本 / 文件）。验收：让 Agent 通过工具完成「记一条碎片 → 总结今天记录 → 生成待办 → 导出笔记」；权限与审批日志正确。
5. **阶段 4 — 工作模式**：工作区管理、工作布局、文件管理器面板、浏览器面板、文件与编辑工具、Shell 工具（超时 / 取消 / 进程树）、Git 工具、web_fetch、完整工具轨迹、Harness todo / 计划模式展示、日常会话在工作模式打开。验收：在工作区里完成读文件、改文件、跑命令、Git 查看与提交的完整流程，路径越界与审批行为符合策略。
6. **阶段 5 — 扩展能力**：web_search 搜索配置（Tavily / Brave / Serper）与服务端搜索开关；MCP（stdio + Streamable HTTP，设置页 + JSON 导入）；Agent Skills；子代理 / 后台代理 + Agent 模板页面；OTel；Azure OpenAI、Anthropic、Gemini、Ollama 适配器与测试连接。验收：每个提供方至少一次真实调用（有 key 的）；MCP 工具调用带审批；一个子代理模板后台完成任务并回传。
7. **阶段 6 — 桌宠与轻量模式**：PetWindow 塑形、简洁图标、状态文字、拖拽与位置记忆、右键菜单、拖放收录；紧凑对话与审批条、隐藏轨迹、停止 / 新对话 / 在主窗口打开；托盘、全局快捷键、单实例、启动与关闭行为、开机自启选项、实时同步。验收：手动清单逐项通过，截图 / GIF 记录。
8. **阶段 7 — 进阶交互**：卡片输出（单选 / 多选 / 确认）、Fork / Undo / 重新生成的快照一致性、会话导出、设置页收尾（权限、模型、MCP、模板、斜杠命令、数据目录）、视觉打磨。验收：卡片作答回传模型、Undo / Fork 后继续对话与快照恢复正确；测试覆盖。
9. **阶段 8 — 打包、CI、文档与终验**：`package.ps1` 产出绿色版 zip 与 MSIX（自签证书与 .cer、安装说明）；GitHub Actions 构建与测试、tag 触发 Release 附件；README、docs/ARCHITECTURE 或设计说明、docs/ACCEPTANCE 手动验收清单、截图 / GIF；完整回归与最终验收。验收：新机器按 README 能装 / 能跑；Release 可下载；CI 绿；验收清单全部打勾。

## 8. 验证、CI 与文档

- 自动化：xUnit 覆盖 Core（存储、迁移、DPAPI、工具策略与路径策略、会话事件与审批、快照恢复、Undo / Fork、Mochi 工具、模板渲染、Provider 构造）。用假 `IChatClient` 脚本化流式与工具调用，不依赖网络；真实 provider 冒烟测试手动执行。
- 手动验收：`docs/ACCEPTANCE.md` 按入口与功能列出步骤、预期与证据；关键流程配截图 / GIF（阶段 6、8 产出）。
- CI：`.github/workflows/ci.yml`（windows-latest，.NET 10，restore / build / test；App 构建视 runner 能力加入）；`release.yml`（tag 触发，构建 zip 与 MSIX；签名证书缺失时产出未签名 MSIX 并说明）。阶段 8 实测；若托管 runner 缺 WinUI 组件，用 winget 配置或本地脚本构建后上传 Release，并在文档写明。
- 文档：中文 README（功能、截图、安装、从源码构建、权限与安全边界、架构入口）、`docs/PLAN.md`（本计划）、`docs/ACCEPTANCE.md`、`LICENSE`（MIT）。产品文字只陈述行为，不写过程回顾。
- Git：直接提交 main，每完成一个任务单元立即提交并推送；动手前查看 `git log` 与推送状态；不提交私钥、.pfx、API Key 与本地数据。

## 9. 风险与对策

- WinUI 3 + MAF 实验能力（后台代理等）：阶段 1 / 5 尽早验证；不可控则自研 SubAgentRunner；只依赖稳定版 1.29.0 包，MCP 用稳定的 `ModelContextProtocol`，不引入 alpha 的 MAF MCP 包。
- 桌宠透明塑形：用无边框置顶窗口 + `SetWindowRgn` 圆形 / 圆角矩形；若区域塑形观感不佳，退回亚克力圆角气泡形态；在 Win11 26300 实测。
- 提供方差异（流式、工具调用、图片、服务端搜索、审批）：统一走 IChatClient 管线；不支持的能力给出清晰错误并禁用对应开关；OpenAI 兼容覆盖多数。
- 跨提供方 / 切换模型恢复会话：优先序列化恢复；不兼容时从消息重建本地历史并提示；每轮结束都落快照。
- Shell 与文件无沙箱：审批 + 根目录与白名单 + 审计日志；README 明说边界。
- 中文搜索：SQL LIKE，上量后再考虑 FTS。
- MSIX 签名摩擦：自签证书 + 公开 .cer + README 步骤；绿色版 zip 作为便携主路径。
- CI 的 WinUI runner 能力：阶段 8 验证，保留本地打包上传的后备路径。
- 范围广：分阶段交付，每阶段可运行；不因无时间限制而堆在一起。

## 10. 假设与不做项

- 假设：许可证 MIT；仓库检出在 `SAST-WoC\Mochi`；仅 Windows 11 x64；仅中文界面；目标框架 `net10.0-windows10.0.26100.0`；关闭 AOT。
- 不做：终端模拟器面板、内置代码编辑器、PDF / Office 解析、公式 / Mermaid / 内嵌 HTML 渲染、MCP OAuth 授权流（先支持静态 header 与 env）、多用户与远程同步、自动更新、贴边吸附 / 自动隐藏（保留位置记忆）、英文界面。
- 实现期需核实但不改变行为的三点：Gemini 原生 IChatClient 适配器的包名与可用性（不可用走 OpenAI 兼容端点）；MAF 1.29 后台代理的可控程度；窗口区域塑形的视觉效果。

## 11. 下一步

1. 批准后 clone `truebigsand/Mochi` 到 `SAST-WoC\Mochi`，提交 `docs/PLAN.md`、README 骨架、LICENSE。
2. 阶段 0 实测最小 WinUI 工程（unpackaged 与 MSIX）并运行空白窗口。
3. 进入阶段 1，搭建 Core 与测试，之后逐阶段交付与验收。
