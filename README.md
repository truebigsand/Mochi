# Mochi

Mochi 是一款基于 .NET 10 与 WinUI 3 的 Windows 桌面 AI 助手，提供日常与工作两种模式，支持本地数据管理、文件与终端工具调用、分级审批、MCP 扩展与轻量悬浮窗。

## 界面预览

| 日常模式（中性石墨 · 深色） | 日常模式（中性石墨 · 浅色） |
| --- | --- |
| ![日常模式 中性石墨 深色](docs/images/daily-neutral.png) | ![日常模式 中性石墨 浅色](docs/images/daily-neutral-light.png) |

| 日常模式（麻薯粉 · 深色） | 日常模式（麻薯粉 · 浅色） |
| --- | --- |
| ![日常模式 麻薯粉 深色](docs/images/daily-mochi.png) | ![日常模式 麻薯粉 浅色](docs/images/daily-mochi-light.png) |

| 工作模式与审计日志 | 外观与设置 |
| --- | --- |
| ![工作模式与审计日志](docs/images/work.png) | ![外观与设置](docs/images/settings.png) |

| 悬浮窗（快问与速记） | |
| --- | --- |
| ![悬浮窗快问与速记](docs/images/overlay.png) | |

## 主要功能

- 双模式工作台：顶部栏在日常与工作模式之间切换，启动时恢复上次使用的模式；未配置模型提供方时显示配置入口提示。
- 多模型提供方：内置常见平台预设（只需填写 API Key，本地 Ollama 免密），并支持自定义 OpenAI 兼容、Azure OpenAI、Anthropic、Gemini 与 Ollama 端点及在线拉取模型列表；API Key 使用 Windows DPAPI CurrentUser 加密存储。
- 对话交互：支持流式输出、Markdown 渲染（表格横向滚动、代码块高亮与复制、HTTP/HTTPS 链接校验）、`/` 斜杠指令、`@` 引用（速记、笔记、待办、对话）、图片粘贴与文件拖入、撤销、分叉、重新生成、导出 Markdown 及按对话开关工具组。用户消息底部与右键菜单均提供带图标的复制、撤销到此、分叉与重新生成操作。
- 日常工具：内置速记（支持剪贴板导入、转待办与多选汇总到对话）、Markdown 笔记（`Ctrl+S` 保存、导出 `.md`、未保存改动确认与键盘上下切换）和待办（状态筛选、截止日期校验与逾期标记）。
- 工作台与审计：左侧按工作区组织对话，右侧提供可拖拽调整宽度的三标签面板（文件预览、WebView2 浏览器、本对话中文审计日志），支持折叠隐藏。
- 安全与审批：内置工具按低、中、高风险分级；路径敏感工具解析真实路径并区分链接重解析点与云端占位符，校验工作区与白名单边界；`web_fetch` 禁用代理直连公网校验并拒绝非文本响应；写文件、删除、移动、Shell 与 Git 写操作默认需要审批，支持允许一次、本会话允许、始终允许、拒绝一次与始终拒绝。
- 扩展能力：支持配置 stdio 与 Streamable HTTP 的 MCP 服务（含编辑、JSON 批量导入、禁用状态单独更新与重连刷新）、Agent Skills 目录与可指定专属模型的子代理模板；联网搜索支持 Tavily、Brave 与 Serper；工作模式支持按需开启 OpenTelemetry OTLP 链路导出。
- 悬浮窗、托盘常驻与全局搜索：默认显示轻量悬浮窗，可在「设置 → 悬浮窗与常驻」配置显隐、置顶、左右贴边吸附、关闭主窗口最小化到系统托盘及全局唤起快捷键（默认 `Ctrl+Alt+M`）。收起态为 64×64 3D 麻薯图标徽标，展开态为 328×452 双标签快问 / 速记面板（支持拖入文本或文件保存速记、Markdown 回复渲染、`Esc` 收起与打开主窗口）；`Ctrl+K` 打开命令与全局搜索面板并可直达匹配条目。
- 三套主题配色：提供中性石墨（默认，透出 Mica 材质）、麻薯粉（柔和渐变与光晕层）与原生 WinUI 3（跟随系统强调色与 Fluent 材质），均支持跟随系统、浅色与深色模式实时切换。

## 运行环境

- Windows 11 22H2 及以上（x64，`MinVersion 10.0.22621.0`）
- 源码构建需要 .NET 10 SDK（`net10.0-windows10.0.26100.0`）与 Windows App SDK 2.7.2

## 安装与构建

从 GitHub Releases 下载时：

- 绿色版：解压 `Mochi-win-x64.zip` 后运行 `Mochi.exe`（自包含 .NET 与 Windows App SDK 运行时）。
- MSIX 安装包：若发布包包含配套的 `Mochi-Dev.cer`，先以管理员 PowerShell 将证书导入 `Cert:\LocalMachine\TrustedPeople`，再运行 `Add-AppxPackage .\Mochi.msix`；未附带证书的 MSIX 为未签名包，需使用绿色版或本地签名后安装。

源码构建与测试：

```powershell
# 运行 Core 单元测试
dotnet test tests\Mochi.Core.Tests\Mochi.Core.Tests.csproj -c Release

# 构建无打包绿色版
dotnet build src\Mochi.App\Mochi.App.csproj -c Release -r win-x64 -p:WindowsPackageType=None

# 打包绿色版 zip、MSIX 与 SHA256SUMS.txt（未提供证书参数时可加 -Unsigned）
pwsh -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1 -Version 1.0.0
```

## 数据位置

- 非打包运行默认数据目录为 `%LOCALAPPDATA%\Mochi\`，可通过环境变量 `MOCHI_DATA_ROOT` 覆盖。
- MSIX 安装运行的数据目录位于 `%LOCALAPPDATA%\Packages\<PackageFamilyName>\LocalState\`。
- 数据库文件为 `mochi.db`（SQLite WAL 模式，启用外键约束），附件存于 `attachments\`，本地技能目录存于 `skills\`。
- 「设置 → 数据与备份」提供统计信息、孤儿附件清理与基于 `VACUUM INTO` 的原子备份导出。

## 品牌资产

- 主图标与多尺寸应用资产位于 `src/Mochi.App/Assets/`。
- 图标母版与宣传视觉备选稿位于 `docs/brand/`。

## 文档

- [架构说明](docs/ARCHITECTURE.md)
- [许可协议](LICENSE)
