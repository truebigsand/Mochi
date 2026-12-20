# Mochi

Mochi 是一款基于 .NET 10 与 WinUI 3 构建的 Windows 桌面 AI 助手，提供日常与工作两种模式，支持本地数据管理、文件与终端工具调用、审批控制、MCP 扩展与轻量悬浮窗。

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

- 双模式工作台：顶部栏在日常与工作之间切换。启动后直接进入日常模式；未配置模型时会在顶部显示配置入口提示。
- 多模型提供方：支持 OpenAI 兼容、Azure OpenAI、Anthropic、Gemini 与 Ollama，API Key 使用 Windows DPAPI CurrentUser 加密存储。
- 对话体验：支持流式输出、Markdown 渲染（表格、代码块复制与 HTTP/HTTPS 链接校验）、`/` 斜杠指令、`@` 引用（速记、笔记、待办、对话、工作区文件）、图片粘贴与文件拖入、撤销、分叉、重新生成、导出 Markdown，以及按对话启停工具组。
- 日常工具：内置速记（支持剪贴板导入与多选汇总到对话）、纯编辑态 Markdown 笔记（`Ctrl+S` 保存、导出 `.md`、未保存改动确认）和待办（状态筛选、截止日期校验与逾期标记）。
- 工作台与工具审计：左侧按工作区组织对话，右侧提供可拖拽调整宽度的三标签面板（文件预览、WebView2 浏览器、本对话审计日志），可折叠隐藏。
- 安全与审批：内置工具按低、中、高风险分级；路径敏感工具通过真实路径解析校验工作区与白名单边界；写文件、删除、移动、Shell 与 Git 写操作默认需要审批，支持允许一次、本会话允许、始终允许、拒绝一次与始终拒绝。
- 扩展能力：支持配置 stdio 与 Streamable HTTP 传输的 MCP 服务（含 JSON 批量导入）、Agent Skills 目录与可指定专属模型的后台子代理模板；联网搜索支持 Tavily、Brave 与 Serper；工作模式可选开启 OpenTelemetry OTLP 链路导出。
- 悬浮窗、托盘常驻与全局搜索：默认显示轻量悬浮窗，支持在「设置 → 悬浮窗与常驻」配置显隐、置顶、贴边吸附、关闭主窗口隐藏到系统托盘常驻与全局唤起快捷键（默认 `Ctrl+Alt+M`）；收起态为 64×64 主题自适应徽标，展开态为 328×452 双标签快问 / 速记面板（支持拖入文本或文件保存速记、`Esc` 收起与打开主窗口，不做跨窗口上下文投递）；`Ctrl+K` 打开命令与全局搜索面板。
- 双主题配色：默认使用中性石墨配色（Windows 11 Mica 云母材质透出），可在设置中实时切换为麻薯粉配色（粉暖渐变与光晕层）及跟随系统 / 浅色 / 深色模式。

## 运行环境

- Windows 10 22H2 或 Windows 11（x64）
- 源码构建需要 .NET 10 SDK（`net10.0-windows10.0.26100.0`）与 Windows App SDK 2.7.2

## 构建与测试

```powershell
# 运行 Core 单元测试
dotnet test tests\Mochi.Core.Tests\Mochi.Core.Tests.csproj -c Release

# 构建无打包绿色版
dotnet build src\Mochi.App\Mochi.App.csproj -c Release -p:Platform=x64 -p:WindowsPackageType=None -p:EnableMsixTooling=false

# 打包绿色版 zip、MSIX、开发证书与 SHA256SUMS.txt
pwsh -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1
```

## 数据位置

- 默认数据目录为 `%LOCALAPPDATA%\Mochi\`，可通过环境变量 `MOCHI_DATA_ROOT` 覆盖。
- 数据库文件为 `mochi.db`（SQLite WAL 模式，启用外键约束），附件存于 `attachments\`，本地技能目录存于 `skills\`。
- 在「设置 → 数据与备份」中可查看统计、清理孤儿附件目录并导出原子备份文件。

## 文档

- [架构说明](docs/ARCHITECTURE.md)
- [许可协议](LICENSE)
