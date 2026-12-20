# Mochi（麻薯）

[![CI](https://github.com/truebigsand/Mochi/actions/workflows/ci.yml/badge.svg)](https://github.com/truebigsand/Mochi/actions/workflows/ci.yml)

一个运行在 Windows 11 上的桌面 Harness：把随手记录、工作区协作和一只常驻桌面的桌宠放在同一个应用里，共用会话、模型、权限与数据。使用 C#、WinUI 3 与 Microsoft Agent Framework 构建。

![Mochi 首页](docs/images/home.png)

## 功能

- **日常模式**：流式对话、碎片记录、笔记（支持 Markdown 编辑/预览切换）、待办、统一搜索（`Ctrl+K` / 顶栏搜索栏）、斜杠命令、`@` 引用、附件；同一套会话可以在工作模式与桌宠里继续。记录可按关键词与日期范围（全部 / 今天 / 近 7 天）筛选并复制正文；待办可设到期日（过期未完成标「已逾期」），按状态筛选（全部 / 未完成 / 已完成 / 已逾期），已完成项按完成时间倒序显示；笔记在切换、新建或离开页面时会自动保存未提交的草稿，未保存草稿点「删除」会先确认舍弃。
- **工作模式**：绑定本地工作区，提供文件读取与编辑、Shell、Git、网页抓取、联网搜索、MCP、Agent Skills、后台子代理、Harness 待办与计划/执行模式；右侧有可折叠、可拖拽调宽的文件预览与 WebView2 浏览器面板。
- **桌宠**：圆形麻薯桌宠常驻桌面，单击展开对话，双击打开日常主界面；支持托盘、全局快捷键、开机自启、拖放文本/文件记碎片、与主窗口实时同步。
- **模型**：OpenAI 兼容端点（DeepSeek、通义千问、Kimi、智谱、OpenRouter、Ollama 兼容端点等）、Azure OpenAI、Anthropic、Gemini 与 Ollama 原生接入；支持常用预设与测试连接。
- **交互**：`show_card` 卡片（单选、多选、确认）、审批（允许一次 / 本会话 / 始终 / 拒绝）、停止、撤销、重新生成、从消息分叉、会话导出 Markdown。
- **界面**：跟随系统明暗的 Mica 背景与无边框标题栏；顶部 AppBar 集成首页、日常/工作双状态开关与设置，标题栏空白区可拖动或双击最大化，系统窗口按钮与 AppBar 等高对齐；Markdown 链接、输入框、按钮、菜单与下拉浮层统一品牌表面、圆角与焦点色，内容对话框默认按钮使用品牌色；聊天区贴底时流式跟随，上滚阅读时保持位置并显示「回到底部」浮钮；宽屏下首页、日常/工作对话与设置内容列居中限宽。
- **数据**：SQLite 本地存储、附件目录、笔记与碎片、待办、模板、斜杠命令、MCP 配置；API Key 使用 Windows DPAPI 当前用户加密。

发布包见 [GitHub Releases](https://github.com/truebigsand/Mochi/releases)。

## 截图

| 日常模式 | 工作模式 |
| --- | --- |
| ![日常模式](docs/images/daily.png) | ![工作模式](docs/images/work.png) |
| **记录（碎片）** | **设置** |
| ![记录](docs/images/records.png) | ![设置](docs/images/settings.png) |

| 桌宠展开 | 桌宠收起 |
| --- | --- |
| ![桌宠](docs/images/pet.png) | ![收起状态](docs/images/pet-collapsed.png) |

截图使用仓库外的演示数据与本地模拟模型服务生成，不代表某个真实服务商的回答。

## 安装

系统要求：Windows 11 x64（最低 10.0.22621；开发与验证环境为 10.0.26300）。界面仅提供简体中文。

### 绿色版（推荐）

1. 从 GitHub Release 下载 `Mochi-win-x64.zip`，或自行运行打包脚本（见下文）生成。
2. 解压到任意可写目录，运行 `Mochi.exe`。
3. 首次启动会显示模式首页。关闭主窗口后应用留在托盘，桌宠继续常驻；只有托盘菜单「退出」才会结束进程。

绿色版是自包含的：.NET 运行时与 Windows App SDK 随包携带，不需要另行安装 .NET。

### MSIX

MSIX 需要由系统信任的签名证书签名后才能侧载安装。发布包如果附带 `Mochi-Dev.cer`，按以下步骤安装：

```powershell
# 以管理员身份运行；证书公钥来自发布包或 scripts/certs/Mochi-Dev.cer
Import-Certificate -FilePath .\Mochi-Dev.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
Add-AppxPackage .\Mochi.msix
```

若发布包没有附带证书，该 MSIX 是未签名产物，请使用绿色版，或在本地用 `scripts/package.ps1` 重新构建并签名（见「打包」）。

## 首次使用

1. 打开设置（首页右上角、侧栏或托盘菜单）→ **模型配置**：可以选择常用预设、填写 API Key，点「测试连接」，保存后点「设为默认」。
2. 进入 **工作模式** → 「添加」工作区，选择一个本地目录。
3. 按需在设置里配置：**联网搜索**（Tavily / Brave / Serper）、**MCP 服务**、**子代理模板**、**斜杠命令**、**文件、技能与遥测**、**工具权限**、**桌宠、快捷键与启动**、**数据**。
4. 日常模式可以直接聊天或记录；工作模式默认绑定当前工作区；桌宠默认在屏幕右下角，位置会记住。

## 使用方式

### 会话与输入

- 发送键可配置：默认 `Enter` 发送、`Ctrl+Enter` 换行；可在设置 → 桌宠、快捷键与启动里改为 `Ctrl+Enter` 发送、`Enter` 换行。
- 输入 `/` 打开斜杠命令菜单，选中后会把提示词插入输入框，由你确认发送。
- 输入 `@` 引用会话、笔记、待办、碎片或工作区文件。
- 支持粘贴附件与把文件拖入输入框；图片按多模态发送，文本内联，其他文件存到附件目录并把路径告诉模型。
- 每条消息下方有「⋯」操作菜单，可复制消息文本（用户消息为「复制消息」，已完成助手回复为「复制回复」，不含工具轨迹）：用户消息可以**回到这里（撤销）**、**重新生成这一轮**、**从这里分叉**；已完成的助手回复可以**重新生成这一轮**与**从这里分叉**。撤销与重新生成会把对应的用户文本放回输入框或按原输入重新请求。
- 聊天停留在底部时，流式回复会持续跟随到底部；向上滚动阅读历史后不会被新内容拉回，右下角显示「回到底部」浮钮，点击浮钮或发送新消息即可回到最新位置。
- 顶栏「导出」把当前会话导出为 Markdown 文件；旁边的图钉按钮把当前会话置顶或取消置顶。
- 会话列表按置顶优先、更新时间倒序排列，置顶项带「置顶」标记；侧栏搜索框按标题与消息内容查找会话。

### 审批、路径与 Shell

- 只读工具默认自动允许；写入、编辑、删除、移动、Shell、剪贴板读写、MCP 调用等默认弹出审批条。
- 审批粒度：允许一次、本会话允许、始终允许（写入工具策略）、拒绝；「始终允许」用于读文件工具时会把对应目录加入白名单。
- 允许根：工作会话是工作区目录，日常/桌宠会话是默认工作目录（默认 `文档\Mochi`），外加白名单目录。根外读取会询问；白名单后自动。
- `run_shell` **没有沙箱**：命令以当前用户权限运行，工作目录为允许根，超时或取消会终止整个进程树，输出会截断。应用通过审批与工具策略限制风险，而不是操作系统隔离；不要在未审查命令的情况下选择始终允许。
- 工具权限可在设置中按工具改成允许 / 询问 / 拒绝；工具权限页可按名称或说明筛选工具，并一键恢复全部默认；MCP 也支持为单个工具自动允许。

### 卡片

模型在需要明确选择或确认时可以调用 `show_card` 展示单选、多选或确认卡片；作答后答案作为工具结果回传，模型在同一回合继续回答。卡片和答案保存在消息块中，主窗口与桌宠会实时同步。

### 工作模式与扩展

- **文件**：目录树、按文件名筛选（匹配达到 300 项或扫描到 40000 项时停止并提示）、文本/图片预览、在资源管理器中打开；未选择工作区或目录不存在时显示空状态。
- **浏览器**：WebView2 面板，带地址栏；未打开页面时显示引导，导航后隐藏。
- **工作区**：左侧可添加、切换、重命名、移除工作区；工作会话默认绑定当前工作区；日常或桌宠会话也可以绑定工作区后在工作模式继续。
- **Harness 待办与模式**：工作模式的工具栏显示 Harness 待办摘要与计划/执行模式；模型通过内置工具管理待办和模式。
- **MCP**：stdio（命令 + 参数 + 环境变量）与 Streamable HTTP（URL + 请求头）；设置页支持 JSON 导入；MCP 工具显示为 `mcp__<server>__<tool>`，仅工作模式可用。
- **Agent Skills**：工作模式从 `<数据目录>\skills`、额外技能目录，以及工作区的 `.agents/skills`、`skills` 目录发现技能；技能目录中每个技能一个子目录，包含 `SKILL.md`。
- **子代理模板**：设置 → 子代理模板；工作模式会提供后台子代理工具，以模板指令在后台任务中工作并通过工具轨迹回传结果。
- **联网搜索**：在工作模式配置搜索提供方后提供 `web_search`；每个模型配置中的「服务端联网搜索」开关控制是否启用提供方原生搜索（仅工作模式，需提供方支持）。
- **遥测**：设置 → 文件、技能与遥测里可开启 OpenTelemetry（仅工作模式），端点留空时读取 `OTEL_EXPORTER_OTLP_ENDPOINT`，重启后生效。

### 桌宠、托盘与快捷键

- 单击桌宠展开对话；单击对话框头部的小麻薯收起；双击桌宠打开日常主界面并进入同一个轻量会话；拖动桌宠可移动并记住位置。
- 右键桌宠：打开日常主界面、打开工作模式、新建对话、置顶开关、设置、隐藏桌宠、退出。
- 拖文本或文件到桌宠：保存为碎片；文件同时保存到当前会话的附件目录，并在桌宠上弹出提示。
- 托盘菜单：显示 / 隐藏桌宠、打开日常、打开工作、设置、退出；左键单击托盘图标切换桌宠对话框。
- 全局快捷键默认 `Ctrl+Alt+M`，用于切换桌宠对话框显隐；可在设置里选择修饰键与字母后「应用快捷键」。如果快捷键被其他程序占用，会提示失败并保留原快捷键。
- 主窗口关闭按钮只收进托盘；桌宠窗口关闭同样只隐藏；只有托盘菜单「退出」结束整个应用。二次启动会激活已运行的实例。
- 桌宠对话隐藏工具调用与工具结果；审批以紧凑确认条显示，仍提供允许一次、本会话允许、始终允许、拒绝；停止、新对话、在主窗口打开都可用。
- 「桌宠、快捷键与启动」里还可以开关置顶、设置开机自启（写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`）和切换发送键。

### 数据与备份

- 默认数据目录：`%LOCALAPPDATA%\Mochi`，其中 `mochi.db` 是 SQLite 数据库，`attachments\<会话 ID>\` 是附件，`skills\` 是应用级技能。
- 设置里「文件、技能与遥测」可修改默认工作目录、白名单目录、额外技能目录与 OTel。
- 「数据」页显示数据目录与统计信息，可以打开数据目录、清理不属于任何现有会话的孤立附件目录，或把当前 SQLite 数据库备份为单独的 `.db` 文件（先写入临时文件再替换目标，备份不包含 `attachments` 与 `skills` 目录）。
- 开发时可以用环境变量 `MOCHI_DATA_ROOT` 指定另一个数据目录。

## 权限与安全边界

- API Key 使用 DPAPI（CurrentUser）加密后保存；仓库与示例数据不包含真实 Key。
- 应用不提供删除会话与工作区的工具；会话删除只能在界面里操作。
- MCP 服务是独立子进程（stdio）或远程 HTTP 端点，其环境变量/请求头同样受本地权限保护；它们能执行的动作取决于服务端实现。
- 联网搜索、网页抓取、MCP HTTP、托管搜索与遥测会把相应查询、URL 或追踪数据发到你配置的第三方服务；`web_fetch` 默认阻止访问回环、内网、链路本地与元数据地址。
- 工作区文件、Shell 与 MCP 调用都存在本地或远端副作用；审批、白名单与工具策略是唯一的保护层。
- 工作模式或工具产物写入工作区前请自行确认目标目录；不要把敏感凭据写入工作区文件或提示词。

## 从源码构建

需要 Windows 11 x64 与 .NET SDK 10（验证环境：10.0.301）；建议安装 Visual Studio 2022/2026 的 WinUI 与 Windows App SDK 组件，以支持 MSIX 工具链。

```powershell
dotnet test tests/Mochi.Core.Tests/Mochi.Core.Tests.csproj
dotnet build src/Mochi.App/Mochi.App.csproj -c Debug -p:Platform=x64 -p:WindowsPackageType=None -p:EnableMsixTooling=false
```

生成的无打包程序位于 `src/Mochi.App/bin/x64/Debug/net10.0-windows10.0.26100.0/win-x64/Mochi.exe`。测试需要网络时使用本机模拟服务，仓库不包含真实 API Key。

## 打包

```powershell
# 生成 scripts/out/Mochi-win-x64.zip 与 MSIX；若没有传入证书，会生成一次性开发证书并输出配套 .cer
./scripts/package.ps1

# 只产未签名 MSIX（CI 无签名凭据时的默认策略）
./scripts/package.ps1 -Unsigned

# 使用指定 PFX 签名
./scripts/package.ps1 -CertificatePath .\my-cert.pfx -CertificatePassword '<password>'

# 带版本标记的发布构建
./scripts/release.ps1 -Version v1.0.0
```

- 绿色版由 `dotnet build`（unpackaged、self-contained）输出直接打包，包含 WinUI 的 PRI 与 XBF 资源。
- MSIX 使用单项目 MSIX 构建，签名由 `signtool` 完成；证书 Subject 必须为 `CN=truebigsand`（与 `Package.appxmanifest` 的 Publisher 一致）。
- 仓库只保存开发证书的公钥 `scripts/certs/Mochi-Dev.cer`；`*.pfx` 不提交。`package.ps1` 会优先使用 `scripts/certs/Mochi-Dev.pfx`（需设置 `MOCHI_PFX_PASSWORD`），否则生成一次性证书，产物在 `scripts/out/`。
- `scripts/out/` 已在 `.gitignore` 中。GitHub Release 工作流在配置了 `MOCHI_PFX_BASE64` 与 `MOCHI_PFX_PASSWORD` Secrets 时签名；未配置时产出未签名 MSIX 并附带说明。

## 测试

- `tests/Mochi.Core.Tests`：72 个 xUnit 测试，覆盖 SQLite 存储与迁移、事务与级联清理、DPAPI 解密告警、工具策略与路径策略（含符号链接与悬空链接越界）、工具工厂、审批与构建失败回滚、流式文本、取消、模型失效回退默认配置、快照恢复、重启恢复（含过期卡片）、MCP 存储与 JSON 导入校验、搜索工具、网页抓取（默认拦截回环/内网地址及显式放行）、模板、卡片、撤销/分叉/重新生成与会话导出。
- 应用层通过本地模拟 OpenAI 流式服务、模拟 MCP stdio 服务与 UI Automation 做了手动回归；完整记录见 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)。

## 文档

- [docs/PLAN.md](docs/PLAN.md)：已批准的实现计划与验收范围。
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)：代码结构、数据流、扩展与系统集成说明。
- [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)：验收记录、截图以及仍需手动或真实凭据验证的项目。
- [LICENSE](LICENSE)：MIT。

## 已知限制

- 仅 Windows 11 x64 与简体中文；不做终端模拟器面板、内置代码编辑器、PDF/Office 解析、公式/Mermaid/内嵌 HTML 渲染、MCP OAuth、多用户、远程同步和自动更新。
- 子代理使用 MAF 的 `BackgroundAgentsProvider`，任务结果通过工具轨迹展示；没有独立的子代理任务面板，后台任务不跨应用重启持久化，`subagent_tasks` 表暂未作为界面数据源。
- 本次交付在无真实第三方凭据的环境中完成：Azure OpenAI、Anthropic、Gemini、Ollama 真实调用，自建 `web_search` 的真实搜索，托管搜索开关，OTel 导出以及 MCP HTTP 传输只完成了实现与构建级验证；以本地模拟 OpenAI 兼容端点、模拟 MCP stdio 与脚本化客户端验证了其余流程。
- 桌宠的鼠标拖拽、右键菜单、拖放收录需要在真实交互式桌面复验；自动回归使用 UI Automation 验证展开、收起与消息交互，相关步骤见 `docs/ACCEPTANCE.md`。
- MSIX 已在本机构建并由自签证书签名；当前会话没有管理员权限把证书加入本机受信任存储，安装步骤未能自动验证，绿色版已验证可运行。