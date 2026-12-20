# Mochi 验收记录

> 记录时间：2026-12-19（Asia/Shanghai）  
> 环境：Windows 11 10.0.26300 x64、.NET SDK 10.0.301、Visual Studio Enterprise 2026 18.7、Windows App SDK 2.7.2。  
> 说明：本次回归在自动化会话中完成，没有真实第三方模型/搜索/追踪服务的凭据；使用本机模拟 OpenAI SSE 服务、模拟 MCP stdio 服务、脚本化 `IChatClient` 与 UI Automation（UIA）操作 WinUI 界面。未打勾的项目在文末给出复验步骤，并不等同于功能缺失。

## 一、构建与打包

| 项目 | 结果 | 证据 |
| --- | --- | --- |
| Core 测试 | 通过 49 / 49 | 本地以 `dotnet test tests/Mochi.Core.Tests/Mochi.Core.Tests.csproj -c Debug` 运行；CI 工作流使用 Release 配置，run 50495829162 与 50496119769 均通过 |
| App Debug 构建 | 成功，0 警告 0 错误 | `dotnet build src/Mochi.App/Mochi.App.csproj -c Debug -p:Platform=x64 -p:WindowsPackageType=None -p:EnableMsixTooling=false` |
| App Release 无打包构建 | 成功，0 错误 | `scripts/package.ps1` 内部执行 |
| 绿色版 | 产出并可运行 | `scripts/out/Mochi-win-x64.zip`；解压到 `_scratch\zip-test` 后启动，窗口 `Mochi` 与 `Mochi 麻薯` 出现 |
| MSIX | 已产出并签名 | `scripts/out/Mochi.msix`，`signtool` 返回 Successfully signed；证书 `CN=truebigsand`，Thumbprint `316834B9832307D7D831A62A92BEBC44EA473A93` |
| MSIX 安装 | 未完成 | `Add-AppxPackage` 返回 `0x80073CF0` / `0x800B0109`：根证书必须受信任；当前用户不是管理员，无法写入 `Cert:\LocalMachine\TrustedPeople/Root`（`LocalMachine` 存储 Open 报「拒绝访问」），CurrentUser 信任不被部署服务接受 |
| GitHub Actions CI | 通过 | 工作流 `.github/workflows/ci.yml`；run [50495829162](https://github.com/truebigsand/Mochi/actions/runs/50495829162)（`0046846`）与 [50496119769](https://github.com/truebigsand/Mochi/actions/runs/50496119769)（`769d10d`）的 Restore、Core tests、Build App (unpackaged) 全部成功 |
| GitHub Actions Release | 通过 | tag `v0.1.0` 触发 run [50496124093](https://github.com/truebigsand/Mochi/actions/runs/50496124093)；Release [Mochi v0.1.0](https://github.com/truebigsand/Mochi/releases/tag/v0.1.0) 附带 `Mochi-win-x64.zip`（109,005,183 字节）、`Mochi.msix`（108,159,439 字节）与 `SHA256SUMS.txt`。本次未配置签名 Secrets，MSIX 为未签名产物，故不带 `.cer` |

构建产物校验（本机打包）：

- `Mochi-win-x64.zip`：122,499,382 字节，`SHA256 8be00d8bc4e80cf74944aa3eb051dca1c7e426f19e120765410a27f97101d62f`
- `Mochi.msix`：108,018,817 字节，`SHA256 efe22762868bd4c66b7911eb9851afdc21e39ec8ab54acde33de9a9318660102`
- `Mochi-Dev.cer`：768 字节，`SHA256 1d5094f4b8b2c5a324b1658be412193b406da1dbb1b08932fe00b02f8c996eed`

产物在 `scripts/out/`（未提交），当前仓库公共证书在 `scripts/certs/Mochi-Dev.cer`。

## 二、阶段验收

### 阶段 0 — 仓库与工具链

- [x] 解决方案包含 Core、App、测试三个项目；最小 WinUI 应用可启动（Debug/Release 均验证过窗口出现）。
- [x] 单项目 MSIX 与 WindowsPackageType=None 两种构建路径可用；绿色版 zip 产出并可运行。
- [x] `.gitignore`、`LICENSE`、`docs/PLAN.md`、README 与打包脚本就位。
- [ ] MSIX 安装（受证书信任/管理员权限限制，见上表）。

### 阶段 1 — Core 基础与 Agent 运行

- [x] SQLite 迁移与各 Store、DPAPI 保护、审批日志、工具策略、路径策略、设置存储。
- [x] `ChatRunner` 流式文本、工具调用与结果、四类审批决策、拒绝、取消、失败回滚、快照保存与恢复、审批暂停后重启恢复。
- [x] `AgentFactory` 的 Harness 组合、Todo/Mode provider、后台代理、技能来源、hosted search 开关、OTel 开关测试/构建。
- [x] 相应的 xUnit 测试（详见 `tests/Mochi.Core.Tests`）通过。

### 阶段 2 — 日常模式主界面

- [x] 首页三种入口（首页/日常/工作），首次启动与上次页面恢复；`lastPage` 实测。
- [x] 日常布局：会话列表、搜索、会话重命名/删除、新建对话；UIA 实测。
- [x] 流式文本、Markdown 渲染、工具轨迹折叠、审批条及四种决策、停止、错误提示、模型切换；通过本地模拟服务与 UIA 实测（审批、停止与完成状态均验证）。
- [x] 会话级自动标题、每个会话的模型记忆。
- [x] 主窗口关闭进托盘、桌宠常驻、托盘退出；UIA/Win32 实测。

### 阶段 3 — Mochi 数据闭环

- [x] 记录（碎片）新增、编辑、删除、标签、来源显示、搜索；UIA 实测（演示数据截图见 `docs/images/records.png`）。
- [x] 笔记、待办的增删改查、标签筛选、导出 Markdown、完成/取消完成；阶段 3 走查通过，相关 Core 测试通过。
- [x] 剪贴板新增：实现并验证了环境限制下的错误提示；本会话环境 Win32 `OpenClipboard` 被拒绝，未能做真实剪贴板成功路径。
- [x] 斜杠命令菜单与设置页管理；`@` 引用（会话、笔记、待办、碎片、工作区文件）；附件选择器与文本附件内容发送。
- [x] 日常模式里的文件读写与 Shell 工具（与工具权限联动）。

### 阶段 4 — 工作模式

- [x] 工作区自动绑定、添加/重命名/移除、工作会话与日常/桌宠会话互通；UIA 实测。
- [x] 文件目录树、文本/图片预览、在资源管理器打开、`read_file` 根内自动放行、根外读取弹出审批。
- [x] 「始终允许」读取后白名单生效，后续根外读取不再询问；UIA 实测。
- [x] `write_file`、`run_shell`、`git_status`、`git_commit` 审批后执行与工具轨迹；UIA 实测（本地 Git 仓库）。
- [x] Harness 待办、计划/执行模式指示与状态刷新；UIA 实测（`ModeBadge` 与 `TodoSummary`）。
- [x] 文件面板与 WebView2 浏览器面板；浏览器通过模拟页面 GET 验证了 CoreWebView2 初始化与导航。
- [x] `web_fetch` 的真实成功抓取与符号链接越界：Core 测试用回环 `TcpListener` 提供 HTML 页面并断言「状态码：200 OK」「本地页」「LOCAL-HTTP-OK」；在临时目录创建指向根外文件的符号链接，`PathPolicy.IsInsideAllowedRoots` 对链接与相对路径均返回 false，`Resolve` 返回根外真实路径。
- [x] 不做终端面板（符合范围）。

### 阶段 5 — 扩展能力

- [x] 设置页：五种模型类型、预设、测试连接、HostedSearch 开关（表单与关联字段）。OpenAI 兼容用本地模拟服务测试连接成功；其余四种只验证构造与 UI 保存。
- [x] 搜索配置页与 `web_search` 工具的启用/隐藏（按模式与 Enabled）；Unit 测试通过。真实 Tavily/Brave/Serper 调用未验证。
- [x] MCP stdio：通过模拟 MCP 服务器验证 `initialize` / `tools/list` / `tools/call`；工具名 `mcp__mcp-mock__echo` 进入请求；首次调用弹审批，允许一次后返回 `ECHO: MCP-OK`；退出时子进程清理。
- [x] MCP 设置页 JSON 导入、服务器保存、刷新连接；UIA 实测。HTTP 传输未做端到端验证。
- [x] Agent Skills：工作模式下发现 `SKILL.md` 并通过 `load_skill` 加载（审批条 → 工具结果含技能正文标记）；日常模式不出现技能工具。
- [x] 后台子代理：默认模板「资料调研」作为后台任务启动，经过等待与取回结果，父回合得到回传并显示在工具轨迹；UIA 与模拟服务日志验证。
- [x] OTel 代码与开关；未用真实 OTLP collector 验证导出。

### 阶段 6 — 桌宠与轻量模式

- [x] `PetWindow` 无边框、置顶（可在设置里切换并用扩展样式验证）、WS_EX_TOOLWINDOW、不进入任务栏/Alt-Tab；`SetWindowRgn` 区域设置（折叠椭圆/展开圆角矩形；Win32 查询区域类型为 3）。
- [x] 启动即显示桌宠（设置 `petVisible=true`）、隐藏后重开恢复隐藏、托盘与热键可重新显示；UIA + 设置 + Win32 实测。
- [x] 单击展开、双击打开日常主界面（用 UIA 连续触发两次按钮的 Click 验证同一处理路径）、头部按钮收起、展开/折叠窗口尺寸与区域切换；UIA 实测。
- [x] 展开后流式对话、隐藏工具轨迹、紧凑审批条（四种决策按钮可见并可用）、停止后恢复、新对话创建 `Origin=Pet` 的会话、在主窗口打开并选中当前会话；UIA 实测。
- [x] 主窗口与桌宠同一会话实时同步（主窗口发消息，桌宠立即出现相同消息与回答）；主窗口新建会话后桌宠侧列表可见；UIA 实测。
- [x] 会话级互斥：`ChatRunner` 用会话锁阻止并发发送；界面禁用另一侧发送按钮。Core 测试覆盖锁冲突。
- [x] 托盘菜单切换桌宠显隐、打开日常、打开工作、设置、退出；通过 UIA 驱动原生托盘菜单逐项验证。
- [x] 全局快捷键：启动读取设置并注册；设置页修改修饰键/字母后实时重新注册、旧热键释放、占用失败回滚；通过 UIA 修改 + Win32 `RegisterHotKey` 冲突检测验证。默认 Ctrl+Alt+M 在本测试机上被其他程序占用，故用 Q 等替代键验证了成功路径，设置页会显示未注册状态。
- [x] 单实例：启动第二个进程后它退出，已有实例显示主窗口；UIA 实测。
- [x] 关闭主窗口隐藏（进程与桌宠继续）、关闭桌宠只隐藏（Alt+F4/WM_CLOSE 拦截）、托盘退出后进程与 MCP 子进程均结束；实测。
- [x] 开机自启：设置页勾选后 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Mochi` 写入带引号的 exe 路径，取消后删除；实测（未重启系统）。
- [x] 发送键设置可写入/读取（enter / ctrlenter 两种），Daily/Work/Pet 的按键处理共用该设置；本次未用真实键盘验证按键行为。
- [x] 桌宠位置在启动时恢复（在数据库中设置 `petX/petY` 后启动窗口位于该位置）；拖动后的位置回写因鼠标注入限制未自动验证。
- [x] 截图：`docs/images/pet.png`、`docs/images/pet-collapsed.png`。
- [ ] 桌宠拖动后的位置记忆、左键单击/双击/拖动阈值、拖放文本/文件到桌宠：需要真实交互式桌面并依赖 OLE 拖放，故留作手动复验（步骤见第三节）。展开/收起、桌宠右键菜单和标题栏按钮已用 UIA 及注入鼠标验证；AppBar 拖动已由用户实测。

### 阶段 7 — 进阶交互

- [x] `show_card` 工具：题目规范化、单选题/多选题/确认题；卡片在消息中展示、作答后作为工具结果回传模型、最终回答继续；卡片答案块与工具结果同时落库。Core 测试 + UIA 实测（主窗口与桌宠各做了一张卡片）。
- [x] 必答校验与提交失败后的重试交互：必答缺失提示与补齐后隐藏用 UIA 实测；提交失败经 SQLite 写锁注入复验（卡片显示「提交失败：SQLite Error 5: 'database is locked'.」，提交与选项恢复可用，释放锁后重试成功）。
- [x] 撤销：删除该用户消息及之后的消息/turns，恢复之前快照，文本放回输入框；Core 测试与 UIA 实测，随后继续对话使用恢复后的快照。
- [x] 重新生成：按用户消息重新截断并恢复快照，保留引用与附件，重新调用同一轮；Core 测试确认消息/快照一致；UIA 实测了消息操作菜单与确认对话框，模拟服务日志确认重新请求。
- [x] 分叉：从用户消息与已完成助手消息创建新会话，复制消息、turns、快照；Core 测试与 UIA 实测（新会话标题带「· 分支」，消息数与 turns 数正确）。
- [x] 用户消息上的「回到这里（撤销）/重新生成这一轮/从这里分叉」菜单与确认框；助手消息的「重新生成这一轮/从这里分叉」菜单只在消息 Complete 时构建并通过编译，本次未单独用 UIA 操作助手消息菜单。
- [x] 会话导出 Markdown：Core 导出器测试；UIA 实测保存对话框并确认文件内容包含标题、来源与消息正文。
- [x] 设置页收尾：模型配置（含测试连接、预设）、工具权限、搜索、MCP、模板、斜杠、文件技能遥测、桌宠快捷键启动、数据；UIA 验证各页可加载并操作主要控件。
- [x] 数据备份：设置页「备份数据库」通过保存对话框导出，生成文件可被 SQLite 打开（会话/消息计数与原库一致）。
- [x] 主窗口位置/大小跨启动恢复（DB 写入 900×600@(200,150)，启动后窗口匹配）；关闭主窗口时保存位置。

### 阶段 8 — 打包、CI、文档与终验

- [x] `scripts/package.ps1` 产出 `Mochi-win-x64.zip` 与 `Mochi.msix`，支持证书/签名/未签名/校验文件；绿色版解压可运行。
- [x] `scripts/release.ps1`、开发证书说明、`.github/workflows/ci.yml`、`.github/workflows/release.yml` 已编写。
- [x] README（中文、安装、使用、权限边界、构建、打包、已知限制）、`docs/ARCHITECTURE.md`、`docs/ACCEPTANCE.md`、截图 `docs/images/*.png`。
- [x] GitHub Actions CI 在 `windows-latest` 上 Restore、Release 配置 Core 测试与 App 无打包构建全部通过（run 50495829162）。
- [x] Release 工作流：tag `v0.1.0` 成功构建并上传绿色版、未签名 MSIX 与校验文件，GitHub Release 可下载。
- [ ] 新机器按 README 安装验证（仅在本机验证了绿色版；MSIX 安装受当前用户权限限制）。

## 三、待手动/真实凭据复验清单

### 1. 桌宠交互（真实桌面会话）

1. 启动 Mochi，确认右下角出现圆形图标桌宠；按住拖动后关闭并重开应用，位置应保持。
2. 单击桌宠应展开圆角对话框；单击头部图标或右上角箭头应收起；双击桌宠应打开日常主界面并进入该轻量会话；拖动距离小于阈值时应仍视为单击。
3. 右键桌宠，逐项验证：打开日常主界面、打开工作模式、新建对话、置顶/取消置顶、设置、隐藏桌宠、退出。
4. 在记事本里选中一段文字拖到桌宠上，确认弹出「已记下 1 条碎片」提示，并且记录视图出现一条来源为「拖放」的碎片。
5. 从资源管理器拖一个文件到桌宠，确认碎片中出现「文件：名称」，并且 `<数据目录>\attachments\<当前桌宠会话>\` 下出现对应附件文件。
6. 确认状态文字随对话变化（待机中 / 思考中 / 等你处理 / 完成 / 出错了）。
7. 用真实键盘验证发送键设置：默认 Enter 发送、Ctrl+Enter 换行；切换到 Ctrl+Enter 发送后行为相反。

### 2. 真实模型、搜索与遥测

1. 在设置 → 模型配置中分别添加 Azure OpenAI、Anthropic、Gemini、Ollama（本地 Ollama 服务）并点击「测试连接」；每种提供方至少真实完成一轮带工具调用的对话。
2. 在设置 → 联网搜索里用真实 Tavily/Brave/Serper Key 点击「测试搜索」，在工作模式确认 `web_search` 出现在工具列表并返回真实结果。
3. 在某个模型配置中开启「服务端联网搜索」，确认仅工作模式启用且提供方支持时生效。
4. 在设置 → 文件、技能与遥测中开启 OTel，配置本地 OTLP collector 端点，重启后检查工作模式回合产生 span。
5. 配置一个 Streamable HTTP MCP 服务器，刷新连接并调用其工具，确认审批与结果回传。
6. 使用真实模型端点重复「日常模式文件读写 — Shell — Git」流程与审批/白名单检查。

### 3. MSIX 与 CI

1. 以管理员 PowerShell 执行：`Import-Certificate -FilePath .\Mochi-Dev.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople`，再执行 `Add-AppxPackage .\Mochi.msix`；从开始菜单启动 Mochi，检查日常/工作/桌宠可用后卸载。
2. 推送 `main` 后查看 GitHub Actions 的 CI 结果；若 `windows-latest` 缺少 WinUI 组件，按 PLAN 第 8 节与 README 记录并使用本地产物。
3. 推送 `v*` tag 验证 Release：没有 Secrets 时检查未签名 MSIX 与说明；配置 `MOCHI_PFX_BASE64`/`MOCHI_PFX_PASSWORD` 后检查已签名 MSIX 与 `Mochi-Dev.cer` 附件。

## 四、证据索引

- 截图：`docs/images/home.png`、`daily.png`、`records.png`、`work.png`、`settings.png`、`pet.png`、`pet-collapsed.png`。演示数据由仓库外的 `_scratch\DemoSeed` 生成，模型配置指向本地模拟服务（provider 名显示为 DeepSeek）；`first-run.png` 是空数据目录首次启动时的首页空状态；`notes-empty.png` / `notes-no-match.png` 分别是笔记列表为空与搜索无匹配时的界面；`work-min.png` 是工作模式在 1220×680 最小窗口下的界面；`delete-dialog.png` 与 `records-dialog.png` 分别是默认按钮为「取消」和「保存」的内容对话框；`markdown-links-before.png` 与 `combo-focus.png` 分别是链接配色修复前、以及链接与下拉框焦点提示条修复后的对话页；`menu-flyout.png` 与 `combo-dropdown.png` 分别是主题化后的消息操作菜单与模型下拉面板浮层；`light-home.png`、`light-daily.png`、`light-settings.png`、`light-dialog.png`、`light-menu.png`、`light-dropdown.png` 是临时强制浅色主题下验证浅色界面时的首页、日常页、桌宠设置分区、记录新增对话框、消息操作菜单与模型下拉面板；`max-daily.png`、`max-work.png`、`max-settings.png` 是 2576×1408 最大化窗口下的日常、工作与设置页；`password-field.png` 是模型配置页聚焦 API Key 密码框时的界面；`tree-selection.png` 是工作页文件树选中 README.md 时的界面；`text-selection-before.png`、`text-selection.png`、`text-selection-light.png` 分别是记录页文本选区修复前（系统蓝）与修复后深、浅主题的局部截图；`tooltip.png` 是附件按钮提示浮层主题化后的截图，`combo-dropdown-selected.png` 是下拉选中背景改为品牌柔粉叠加后的模型下拉面板；`scroll-to-bottom.png` / `scroll-work.png` 是日常与工作页上滚后出现回到底部浮钮的界面，`scroll-streaming-up.png` 是流式输出中上滚阅读的忙碌态，`scroll-follow-final.png` 是贴底发送后完整跟随到回复末尾的界面；`session-no-match.png` / `work-session-no-match.png` / `records-no-match.png` / `todos-no-match.png` 是日常、工作会话与记录、待办搜索无结果时的空状态提示；`message-copy-menu.png` 是助手消息操作菜单中新增「复制回复」项后的界面；`titlebar-maximized.png` / `titlebar-restored.png` 是标题栏空白区双击最大化后与再次双击还原后的界面；`work-composer-before.png` / `work-composer-after.png` 是工作页输入框占位文案换行修复前后的界面对比；`pet-menu.png` 是折叠桌宠的右键上下文菜单；`home-no-model.png`、`daily-no-model.png`、`work-no-model.png` 是未配置模型时三个页面的提示栏与「打开设置」按钮；`notes-autosave.png` 是笔记自动保存验证后的笔记页；`light-tree-focus-before.png` / `light-tree-selection.png` 是浅色主题文件树焦点框修复前后对比，`light-scroll-to-bottom.png` 与 `light-no-model.png` 分别是浅色下回到底部浮钮与无模型提示界面；`browser-empty-url.png` 是浏览器地址为空点击「前往」后底部显示「请输入网址。」提示的界面。
- Core 测试：`tests/Mochi.Core.Tests`（53 个），覆盖阶段 1–7 的核心逻辑。
- 手动 UI 回归脚本位于仓库外的 `_scratch`，未随仓库提交；自动化操作均通过 UIA/Win32 对真实运行中的 WinUI 应用执行。

## 五、界面返工复验（2026-12-19 至 2026-12-20）

本节的坐标来自 1266×813（DWM 可见区域）的实际应用窗口，窗口左上角位于屏幕 (127, 90)，100% DPI；UIA 名称/自动化 ID 与 `src/Mochi.App` 对应。

- **标题栏按钮与 AppBar 对齐**：主窗口 AppBar 高 48；`AppWindow.TitleBar.PreferredHeightOption = Tall` 后，UIA 测得 Minimize / Maximize / Close 三个系统按钮的矩形均为 48×48，顶部与窗口顶部对齐（y=90）；首页按钮为 38×38，位于 y=96（AppBar 内 5px 边距），模式开关与设置按钮同为 38 高。
- **模式切换**：AppBar 中的模式控件是双状态 switch（184×38 容器、90×32 滑块、两个 90 宽状态区）。在设置页时 UIA 读到 Home=Off、Daily=Off、Work=On、Settings=On；截图中「日常」未选中文本为二级文字色，「工作」的深色文字由位于滑块上的前景层绘制，两种状态都居中且不被裁切。
- **列表圆角与选择**：`SessionListItemStyle` 改为自定义 `ListViewItem` 模板，由 `Border` 绘制选中/悬停背景（圆角 10）；会话、最近会话、笔记、设置分区和设置页内的列表都使用同一容器样式。用 UIA 在会话列表中选择「检查示例项目结构」后，标题变为该名称；设置页 9 个分区都能加载。
- **输入区**：所有 TextBox/ComboBox 使用 10px 圆角与 34px 高度下限；聊天输入框在 Rest / PointerOver / Focused / Disabled 下的背景与边框都设为透明，外层只保留一个圆角 18px 的容器。附件、发送、停止按钮与多行输入框垂直居中，移除折叠行上的固定 `RowSpacing`，因此在提示词或正文折行时发送按钮仍与文本块中心对齐；空闲时停止按钮隐藏，生成时才显示。UIA 设置文本并点击发送后收到「这是 Mochi 的测试回复。」。
- **桌宠白边**：清除了 `WS_CAPTION`、`WS_THICKFRAME` 与扩展样式中的 `WS_EX_APPWINDOW`（并设置 `WS_EX_TOOLWINDOW`），同时调用 DWM 去掉边框与圆角偏好；窗口根背景改为不透明的 `PetBackgroundBrush`。展开后窗口最外圈像素为内容色 (27,30,38)，不再出现白色条带。
- **应用图标与桌宠**：新增由代码生成的「麻」字渐变图标，写出 `Assets/Mochi.ico`、`Mochi-256.png`、全部 MSIX 磁贴/锁屏/启动 PNG 资源；`ApplicationIcon` 写入 exe，主窗口与桌宠调用 `AppWindow.SetIcon`，托盘从同一 ico 加载。`WM_GETICON` 和 `ExtractAssociatedIcon` 取到的图标均为 32×32 且与源文件一致。删除 `MochiPetVisual.xaml/.xaml.cs`；桌宠折叠态为 80×80 圆形，窗口内使用同一图标；展开态为 300×420；展开头部显示标识、状态文字与新对话 / 打开主界面 / 收起按钮。UIA 点击收起后从 300×420 回到 80×80 并位于保存位置。删除 AppBar 的「麻薯 · 桌面 Harness」副标题，品牌区只保留图标与「Mochi」。
- **会话与工具卡片**：助手消息增加头像标记，桌宠模式下助手消息使用圆角气泡；用户气泡为 16px 圆角；卡片/审批卡片圆角为 14（桌宠 12）；消息操作按钮改为图标按钮。
- **标题栏系统按钮**：`WM_NCHITTEST` 在最小化/最大化/关闭位置分别返回 HTMINBUTTON / HTMAXBUTTON / HTCLOSE；注入鼠标后单击最小化得到 `iconic=True`，单击最大化得到 `zoomed=True`，不再需要多次点击。根因是 AppBar 的拖动处理器接管了右上角点击；现在处理器跳过右侧 146 逻辑像素，系统按钮恢复原本的单击处理。AppBar 空白区域拖动从 (127,90) 移到 (47,50)，用户已确认真实拖动可用。
- **主题一致性**：复选框、单选按钮选中态在深、浅主题资源中都覆盖为品牌粉与对比色内部标记（`CheckBoxCheck*`、`RadioButtonOuterEllipseChecked*`、`RadioButtonCheckGlyphFill*`）；InfoBar 信息级图标使用品牌粉底与对比色前景（`InfoBarInformationalSeverityIconBackground/Foreground`）。本机深色主题下实测设置页已勾选的「桌宠始终置顶」由系统蓝变为品牌粉，未勾选态保持中性描边；空数据目录首次启动首页的提示条信息徽标也由系统蓝变为品牌粉。单选按钮的激活态配色来自同一组资源替换，本轮未单独截取激活提问卡。
- **笔记空状态与输入框聚焦**：空数据目录下笔记左列显示「还没有笔记。点「新建笔记」，或让助手从记录里整理。」，保存一条笔记后列表出现、提示消失；在笔记搜索框输入无匹配关键词时显示「没有找到匹配的笔记。」并清空列表。输入框聚焦边线（`TextControlBorderBrushFocused`）由系统蓝改为品牌粉，实拍侧栏搜索与笔记搜索框可见粉色圆角描边；聊天输入框因局部资源覆盖仍保持透明边框。截图见 `notes-empty.png` 与 `notes-no-match.png`。自定义按钮与 Toggle 样式的键盘焦点描边使用 `BrandAccentBrush` 与 `PetBackgroundBrush`；窗口加载后焦点落在 Shell 中 0×0 的 `InitialFocusSink`，启动首页不再出现首页按钮的焦点框；文本框选区高亮也改为 `BrandAccentBrush`。
- **首次启动空状态**：使用空数据目录启动时，首页模型配置提示条、hero 内容、两张模式卡片与页脚都落在同一个 940 逻辑像素宽的居中列内，提示条与卡片左右边缘对齐；最近会话显示自动创建的桌宠对话，无溢出或裁切。
- **窗口尺寸与窄宽布局**：主窗口默认尺寸 1240×800，最小 1220×680。`SetWindowPos(900×560)` 与 UIA `TransformPattern.Resize(900,600)` 均被夹取到 1220×680；工作模式在 1220×680 下标题「检查示例项目结构」与副标题完整显示，不再出现 1100×640 时标题被截成「检…」的情况；空数据首次启动在 1240×800 下提示条、卡片与页脚仍同宽对齐。截图见 `work-min.png` 与更新的 `first-run.png`。
- **窗口位置与最大化状态持久化**：普通 1280×820 启动后用 UIA `TransformPattern.Resize(1400, 860)`、最大化并关闭主窗口，进程隐藏到托盘，保存 `mainX=120、mainY=90、mainW=1400、mainH=860、mainMaximized=true`。重启后 UIA 读取初始状态为 `Maximized`；还原 `Normal` 后窗口边界为 `120,90,1400×860`；再缩为 `1320×780` 以普通态关闭，保存 `mainW=1320、mainH=780、mainMaximized=false`；再次重启为 `Normal`、边界 `120,90,1320×780`。修复前关闭最大化窗口会保存 `mainX=-8、mainY=-8、mainW=2576、mainH=1408`，重启后成为越界的大号普通窗口。托盘退出走同一 Closing 持久化路径。
- **超宽屏内容列限宽**：`DailyView.ChatArea` 设 `MaxWidth=1120`、`WorkView.ChatArea` 设 `MaxWidth=1280`、`SettingsView` 内容网格设 `MaxWidth=1320`，覆盖日常对话/记录/笔记/待办、工作对话与全部设置分区；常规 1280 窗口和 1220×680 最小窗口的可用宽度低于上限，布局不变。2576×1408 最大化窗口实测（UIA，窗口左上 -8,-8）：日常 `TitleText` 边界 `880,68,748×30`、`ModelPicker` 为 `1636,71,198×42`（居中内容列 x=852..1972，宽 1120）；工作 `TitleText` 为 `606,68,908×30`、`ModelPicker` 为 `1522,71,198×42`（内容列 x=578..1858，宽 1280）；设置 `SectionList` 为 `627,142,198×342`，内容整体居中且不再横跨整屏。截图见 `max-daily.png`、`max-work.png`、`max-settings.png`。
- **密码框样式统一**：`PasswordBox` 默认样式原先未套用 TextBox 的圆角与高度，模型配置与联网搜索的 API Key 字段为 32 高、4 圆角。新增隐式 `PasswordBox` 样式（10px 圆角、34 最小高度、品牌选区高亮与焦点描边）；UIA 实测模型配置页 API Key 字段边界高度由 32 变为 34，与名称、Base URL、模型名输入框一致，聚焦时显示品牌粉圆角边框。截图见 `password-field.png`。
- **下拉框与单选按钮焦点**：`ComboBoxBackgroundBorderBrushFocused` 覆盖为品牌粉（深 #F2A9BB、浅 #C54A6E），ComboBox 与 RadioButton 的焦点描边也套用品牌色；UIA 聚焦日常页模型下拉框后实拍可见粉色圆角边框，下拉内容保持可读；单选按钮 checked 资源已在已答提问卡的禁用态截图中不再呈系统蓝。
- **内容对话框主题**：新增 `DialogSurfaceBrush`（深 #242730、浅 #FFFFFF）与隐式 `ContentDialog` 样式（1px 品牌描边、16px 圆角），22 处 `ContentDialog` 统一经 `DialogTheme.Apply` 在打开后套用按钮与焦点资源。实测笔记删除确认（`DefaultButton=Close`）的默认「取消」按钮、记录「＋ 记一条」新建对话框（`DefaultButton=Primary`）的默认「保存」按钮均为品牌粉（背景像素 #F2A9BB），另一按钮为中性圆角；对话框中聚焦的多行文本框显示品牌粉圆角边框（`标签（可选）` 未聚焦保持中性），连续两次复测填充色一致。此前默认按钮由 WinUI 模板硬编码的 `AccentButtonStyle` 渲染为系统亮蓝，弹层内文本框焦点也回退系统蓝。截图见 `delete-dialog.png`、`records-dialog.png`。
- **Markdown 链接与下拉框焦点提示条**：`MarkdownView` 的 `LinkInline` 与 `AutolinkInline` 都设置 `Foreground = MochiPalette.Accent(dark)`。在隔离的数据目录里写入含 `[Mochi 文档](...)`、裸 URLs 与第二个链接的助手消息，修复前链接为系统浅蓝（消息文本区域青蓝像素 473、品牌粉 0），修复后同一区域青蓝 0、品牌粉 407（其中 #F2A9BB 为 405），与行内代码同色。聚焦日常页模型下拉框时，ComboBox 模板 Focused 状态的左侧提示条由 `ComboBoxItemPillFillBrush` 系统蓝改为品牌粉；同一窗口的下拉框区域统计青蓝 0、品牌粉 412，粉色圆角边框保留。截图见 `markdown-links-before.png` 与 `combo-focus.png`。
- **菜单浮层与下拉面板主题**：新增隐式 `MenuFlyoutPresenter`（背景 `DialogSurfaceBrush`、1px `CardStrokeBrush` 边框、12px 圆角）、`MenuFlyoutItem`/`ToggleMenuFlyoutItem`（品牌粉焦点描边）与 `ComboBoxItem`（品牌粉焦点描边）样式，并覆盖 `ComboBoxDropDownBackground`/`ComboBoxDropDownBorderBrush`。实测消息操作菜单浮层背景为 #242730（截图内 11,846 像素），焦点描边由白色改为品牌粉 #F2A9BB（799 像素），文字保持白色；模型下拉面板背景由默认 #393939 改为 #242730，选中项叠加为 #2F323A，焦点描边与左侧提示条共用品牌粉（#F2A9BB 842 像素），选中项文字可读。截图见 `menu-flyout.png`、`combo-dropdown.png`。
- **浅色主题修复与验证**：以临时 `RequestedTheme="Light"` 构建验证浅色主题时发现，深色根画刷遮蔽了 `Light` 主题字典，且根级系统资源覆盖对内置控件不生效，导致浅色下主区域变亮而侧栏/AppBar/卡片仍为深色、部分按钮黑字深底、复选框与单选按钮回退系统蓝、标题栏系统按钮的白色字形在浅色 AppBar 上不可见。修复方式：把全部主题画刷移入 `XamlControlsResources` 之后合并的 ResourceDictionary 的 `Light`/`Default` 主题字典（`BrandMarkBrush` 保留在根资源），使应用画刷与 WinUI 内置控件（勾选框、单选按钮、焦点边线、菜单、下拉面板）都按当前主题解析；`MainWindow` 按 `Shell.ActualTheme` 设置系统标题栏按钮前景（深色 #FFFFFF、浅色 #1B1E26），并在 `ActualThemeChanged` 与 `Loaded` 时刷新。临时浅色构建下遍历首页、日常、记录、笔记、待办、工作、设置 9 个分区、内容对话框、菜单/下拉浮层与桌宠展开/收起：卡片与页面均为浅色表面、文字对比正常，勾选的「桌宠始终置顶」复选框为品牌 #C54A6E（设置分区抽样像素 330，不再出现系统蓝 (0,103,192)），禁用单选按钮使用浅品牌粉（#F9EDF1 等），弹层为浅色表面与 #C54A6E 焦点/提示条，标题栏按钮深色可见；恢复默认构建后再次核对深色首页、设置勾选框、内容对话框、菜单与下拉浮层保持原样。浅色截图见 `light-home.png`、`light-daily.png`、`light-settings.png`、`light-dialog.png`、`light-menu.png`、`light-dropdown.png`。
- **文件树选中态品牌化**：工作页右侧文件树（`FilePanel`）原选中行使用 WinUI 默认灰色背景与系统青蓝指示条；在主题字典中覆盖 `TreeViewItemBackgroundSelected` / `...PointerOver` / `...Pressed`（深 `#24F2A9BB`、`#38F2A9BB`；浅 `#24C54A6E`、`#33C54A6E`）与 `TreeViewItemSelectionIndicatorForeground*`（深 `#F2A9BB`、浅 `#C54A6E`）。选中 README.md 实拍：选中行背景由灰色 `(44,46,54)` 变为品牌柔粉叠加后的 `(61,53,62)`，左侧指示条由系统青蓝 `(76,194,255)` 38 像素变为 `#F2A9BB` 38 像素；区域统计青蓝 0、品牌粉 40 像素，文件名保持白色可读。截图见 `tree-selection.png`。
- **文本选区高亮与可读性**：`TextBlock` 增加隐式样式，把 `SelectionHighlightColor` 绑定到 `TextSelectionHighlightBrush`；`TextBox` 与 `PasswordBox` 的选区高亮同步改用该资源，深浅主题均设为深玫红 `#9B3E5E`。修复前实测：记录页可选中文本块选中时使用系统蓝 `(0,120,212)`（选中区域 2,472 像素）；记录页搜索框使用浅粉 `(242,169,187)` 作选区背景，系统仍以白字绘制选中文本，对比度约 1.88:1。修复后深色记录文本选区、深色与浅色搜索框选区的背景均为 `(155,62,94)`（分别 2,472 / 985 / 985 像素），选中文字保持白色；浅色主题记录文本选区背景同为 `(155,62,94)`，白字对比度 6.47:1。截图见 `text-selection-before.png`、`text-selection.png`、`text-selection-light.png`。
- **提示浮层与下拉选中背景**：新增隐式 `ToolTip` 样式（`DialogSurfaceBrush` 背景、1px `CardStrokeBrush` 边框、8px 圆角、Padding 10,6），并在深浅主题字典中覆盖 `ComboBoxItemBackgroundSelected` / `...SelectedUnfocused` / `...SelectedPointerOver` / `...SelectedPressed`（深 `#24F2A9BB` / `#38F2A9BB`，浅 `#24C54A6E` / `#33C54A6E`）。实测悬停「附件」按钮：提示浮层背景像素由 `(45,45,45)` 变为 `(34,37,46)`（`DialogSurfaceBrush` #F2242730），尺寸 76×41→78×39，白字保持可读；展开模型下拉框：同名选中行背景像素由 `(47,50,58)` 变为 `(63,56,66)`，面板保持深色表面、品牌粉提示条与焦点边框。截图见 `tooltip.png`、`combo-dropdown-selected.png`。
- **聊天滚动保持与回到底部浮钮**：`DailyView` 与 `WorkView` 的 `MessagesScroll` 增加 `ViewChanged` 处理：距底 ≤24px 视为贴底并随流式内容持续跟随；`VerticalOffset` 减小时判定用户上滚，停止自动跟随并显示 36×36 的 `ScrollToBottomButton`（`ScrollToBottomButtonStyle`：`DialogSurfaceBrush` 表面、`CardStrokeBrush` 1px 边框、18 圆角、品牌柔粉悬停/按下）。实测（慢速 mock，每块 0.25s）：日常长会话（`整理今天的记录`）加载停在 100% 且浮钮不显示；滚到 0% 后浮钮出现（36×36），点击回到 100% 且浮钮隐藏；发送消息后流式期间保持跟随（中段 92.22%、结束 99.63%，均在 24px 贴底阈值内），浮钮不出现并完整显示回复末尾；流式进行中滚到 0% 后 1.4s 仍保持 0%（此时停止按钮可见、`busy=True`），浮钮可见，点击后回到 99.63% 并隐藏；之后流式余下内容继续贴底。工作页（`检查示例项目结构`）同样通过 0%→点击→100% 与浮钮显隐验证。截图见 `scroll-to-bottom.png`、`scroll-work.png`、`scroll-streaming-up.png`、`scroll-follow-final.png`。
- **搜索无匹配空状态**：日常与工作侧栏的会话搜索、记录页与待办页在查询无结果时分别显示「没有找到匹配的会话。」「没有找到匹配的记录。」「没有找到匹配的待办。」；无查询时保留各自原有的空列表提示（笔记页原有逻辑不变）。实测在演示数据中向四个搜索框输入不存在的关键词，UIA 读到对应文本且均 `offscreen=False`：日常会话提示矩形 `200,368,120×16`、记录 `822,543,140×19`、待办 `822,542,140×19`、工作会话 `200,501,120×16`；截图见 `session-no-match.png`、`work-session-no-match.png`、`records-no-match.png`、`todos-no-match.png`。
- **消息操作菜单复制**：`MessageView.BuildActionMenu` 为用户消息添加「复制消息」、已完成助手消息添加「复制回复」，按顺序拼接所有非空纯文本块并写入 `DataPackage` 剪贴板；无文本块的助手消息不显示复制项。实测在 `整理今天的记录` 会话：助手 `消息操作 4` 菜单顺序为「复制回复 | 重新生成这一轮 | 从这里分叉」，触发后剪贴板长度 74，以「已经拆成三条待办： 1. 收集今天所有会议纪要，标出行动项。 2. 为每条行动项补上负责人和截止时间。」开头；用户 `消息操作 1` 菜单顺序为「复制消息 | 回到这里（撤销） | 重新生成这一轮 | 从这里分叉」，触发后剪贴板为「帮我整理今天的记录和想法，并给出明天最重要的三件事。」（长度 26）。菜单截图见 `message-copy-menu.png`。
- **标题栏拖动与双击最大化**：重写 `AppBar` 手势处理：按下时捕获指针并记录光标与窗口位置，`PointerMoved` 超过 4px 后通过 `AppWindow.Move` 跟随光标，`PointerReleased`/`PointerCaptureLost` 结束拖动；`DoubleTapped` 处理空白区域双击最大化/还原，继续跳过右侧 146px 系统按钮区与内部控件。鼠标注入实测（窗口初始 `120,90,1280×820`）：单击空白区后矩形与 `IsZoomed=False` 均不变；拖动空白区后移到 `171,117`（尺寸保持 `1280×820`），随后鼠标点击设置按钮可打开设置页并出现「模型配置」项（`modelSectionFound=True`）；双击空白区后 `IsZoomed=True`、窗口矩形 `-8,-8,2576×1408`；再双击还原为 `120,90,1280×820`、`IsZoomed=False`。截图见 `titlebar-maximized.png`、`titlebar-restored.png`。
- **工作页输入框占位适配**：工作页对话列较窄，原占位文案「描述任务或提问…（Enter 发送，Ctrl+Enter 换行；/ 指令，@ 引用）」在 1280 宽窗口下换成两行，使输入框高 50px。现缩短为「描述任务或提问…（Enter 发送，Ctrl+Enter 换行）」，完整发送键、`/` 指令与 `@` 引用提示移到输入框的 `ToolTipService.ToolTip`。同一窗口与数据实测 `InputBox` 矩形由 `435,815,402×50` 变为 `435,831,402×34`（高度 50→34），附件按钮保持 34×34 并垂直居中，占位保持单行。截图见 `work-composer-before.png`、`work-composer-after.png`。
- **桌宠右键菜单与弹出方向**：折叠桌宠的右键菜单包含「打开日常主界面 / 打开工作模式 / 新建对话 / 取消置顶（置顶显示）/ 设置 / 隐藏桌宠 / 退出」7 项并沿用品牌 `MenuFlyout` 样式；按桌宠中心位于工作区上半区或下半区选择向下（`BottomEdgeAlignedLeft`）或向上（`TopEdgeAlignedLeft`）展开。实测（工作区 2560×1408）：桌宠位于 `300,250` 时菜单弹窗矩形 `290,332`、`150×253`（原先默认向上弹出会被夹到 `265,11` 并压住桌宠）；桌宠位于 `2300,1250` 时菜单弹窗矩形 `2290,1011`、`150×253`，屏幕截屏确认菜单完整显示在桌宠上方并留有间距。UIA 读到全部 7 个菜单项；`FlyoutPlacementMode.Auto` 在本机 WinUI 3 上触发 0xc000027b 崩溃，因此改用显式上下半区判断。截图见 `pet-menu.png`。
- **无模型提示栏直达设置**：首页 `SetupBar` 增加 `ActionButton`「打开设置」；日常与工作页的 `NoticeBar` 在「还没有模型配置」分支挂载 `MochiSubtleButtonStyle` 的「打开设置」按钮，错误提示与正常状态会清除该按钮；两页的 `ModelPicker` 同时设置 `PlaceholderText="未配置模型"`，无模型时不再显示空白选择框。使用删除全部模型配置的演示数据实测：三个页面均显示提示标题「还没有模型配置」与按钮，按钮矩形分别为首页 `749,180,82×35`、日常 `834,830,74×34`、工作 `482,818,74×34`；UIA 触发按钮后均打开设置页并找到「模型配置」项（`settingsPage=True`）；重新截图确认日常与工作页的选择器显示「未配置模型」。截图见 `home-no-model.png`、`daily-no-model.png`、`work-no-model.png`。
- **笔记未保存草稿自动保存**：`NotesView` 通过 `Editor_TextChanged` 跟踪三个编辑框的未保存状态（`LoadEditor`/`BeginNew` 时抑制），在切换笔记、新建笔记、编辑中搜索或刷新、离开笔记页与外部笔记变化时调用 `AutoSaveDraft`；空草稿不新建，未填标题使用「未命名笔记」，自身写入通过 `_ignoreSelfChange` 抑制重复刷新。实测（演示数据副本 `data-notes-test`）：编辑「周会纪要 · 12 月 19 日」追加「自动保存-切换测试-111」后切换到「读书摘录：慢就是快」，再切回时正文长度 74→88 且包含该标记，测试库中该笔记 `ContentMd` 长度 88 并含标记；点击「新建笔记」填写标题「自动保存草稿」与正文「DRAFT-AUTOSAVE-222」后切到「对话」再回「笔记」，列表出现该条目且正文保留；再追加「 SEARCH-DIRTY-333」并在搜索框输入「自动保存草稿」触发刷新，搜索后草稿仍在列表中且正文含两个标记，测试库中该笔记 `ContentMd` 长度 35、同时含 `DRAFT-AUTOSAVE-222` 与 `SEARCH-DIRTY-333`。截图见 `notes-autosave.png`。
- **笔记与待办可访问名称**：`NotesList` 设置 `AutomationProperties.Name="笔记列表"`，每个笔记项按标题设置名称；编辑区三个输入框分别命名为「笔记标题」「笔记标签」「笔记正文」；待办卡片复选框按条目标题为「待办：<标题>」。UIA 实测：笔记列表名称为「笔记列表」，3 个条目名称为「Mochi 使用心得 | 周会纪要 · 12 月 19 日 | 读书摘录：慢就是快」；三个编辑框名称分别为「笔记标题」「笔记标签」「笔记正文」；待办页 3 个复选框名称为「待办：给 Mochi 补一组验收截图 | 待办：复盘今天的工作流 | 待办：整理本周的会议纪要」。
- **记录与待办对话框的非空校验与可访问名称**：`RecordsView.EditAsync` 与 `TodosView.EditAsync` 为输入框设置 `AutomationProperties.Name`（记录内容、记录标签；待办标题、待办备注、待办标签），并把 `ContentDialog.IsPrimaryButtonEnabled` 绑定到必填输入框去空白后的非空状态；空白时「保存」禁用，输入后启用，避免对话框关闭后静默丢弃。UIA 实测：打开「记一条」对话框未输入时保存按钮 `IsEnabled=False`，向「记录内容」输入「对话框校验测试」后变为 `True`；打开「新建待办」对话框未输入时 `False`，向「待办标题」输入「对话框待办」后变为 `True`。
- **重命名对话框非空校验**：日常会话、工作会话与工作区重命名对话框的输入框设置可访问名称「会话标题」/「工作区名称」，并将 `IsPrimaryButtonEnabled` 绑定到输入去空白后的非空状态；工作区重命名采用相同绑定。UIA 实测日常页与工作页的「重命名会话」对话框：初始（已有原名称）保存按钮 `True`，输入三个空格后 `False`，输入「重命名测试」后 `True`；随后取消，未修改会话。
- **设置页可访问名称补全**：模型配置、斜杠命令、子代理模板、MCP 服务、文件/技能与遥测、联网搜索、工具权限、桌宠与启动等设置页为输入框、下拉框与动态列表项补充 `AutomationProperties.Name`（配置名称、Base URL、模型 / 部署名、常用预设、服务类型、API Key；命令名称/描述/提示词；模板名称/描述/子代理指令；MCP 服务名称、传输方式、启动命令、命令参数、服务 URL、请求头、环境变量、自动允许的工具；默认工作目录、白名单目录列表、额外技能目录列表、OTel 端点；搜索提供方、搜索 API Key；发送键、快捷键修饰键、快捷键字母）。列表与条目分别命名为「模型配置列表」「斜杠命令列表」「子代理模板列表」「MCP 服务列表」、目录值与「<工具名> 权限」。UIA 逐页实测上述名称均可找到：模型配置列表 1 项「★ DeepSeek · deepseek-chat」；斜杠命令列表 3 项「总结今天的记录 · 内置 | 整理今天的待办 · 内置 | 生成周复盘 · 内置」；子代理模板列表 3 项「资料调研 | 代码审查 | 测试设计」；工具权限页前 4 个下拉框「get_current_time 权限 | mochi_search 权限 | notes_list 权限 | notes_read 权限」；MCP 服务列表与白名单/技能目录列表当时为空，仅验证列表名称与各表单字段。
- **笔记 Ctrl+S 保存**：笔记页「保存」按钮新增 `Ctrl+S` 键盘加速键与「保存（Ctrl+S）」提示。实测在笔记「Mochi 使用心得」正文追加 ` CTRL-S-TEST-777` 后聚焦编辑框并按 Ctrl+S：界面读到「已保存。」状态文本；测试库中该笔记 `ContentMd` 长度 52 且包含 `CTRL-S-TEST-777`。
- **主界面核心控件可访问名称**：日常/工作输入框命名为「输入消息」「输入任务或问题」，会话搜索「搜索会话」，会话列表「会话列表」，模型选择器「模型选择」，工作区选择「工作区选择」，消息滚动区「消息列表」；首页最近会话列表「最近会话」；记录/待办/笔记搜索框分别为「搜索记录」「搜索待办」「搜索笔记」；文件面板树「文件树」、文本预览「文件预览」、图片预览「图片预览」；桌宠展开输入框「输入消息」。UIA 实测：日常页 `InputBox='输入消息'`、`SessionList='会话列表'`、`ModelPicker='模型选择'`、`MessagesScroll='消息列表'`、`SearchBox='搜索会话'`；工作页 `InputBox='输入任务或问题'`、`ModelPicker='模型选择'`、`WorkspacePicker='工作区选择'`、`MessagesScroll='消息列表'`、`Tree='文件树'`；首页 `RecentsList='最近会话'`。
- **代码块复制反馈复位**：`MarkdownView` 的代码块「复制」按钮写入剪贴板后显示「已复制」，2 秒后自动恢复为「复制」（重复点击重置计时）；写入异常时显示「复制失败」并同样复位。实测在含 `Console.WriteLine("hi");` 的演示会话中点击「复制」：按钮立即变为「已复制」，剪贴板内容包含 `Console.WriteLine`；2.3 秒后「复制」按钮恢复存在且「已复制」按钮消失。
- **浅色主题复查与列表焦点框品牌化**：临时以 `RequestedTheme="Light"` 构建抽查新近控件：上滚回到底部浮钮、无模型提示与「打开设置」按钮、模型选择器「未配置模型」占位显示正常（`light-scroll-to-bottom.png`、`light-no-model.png`）。文件树选中项焦点框在浅色下原为深色系统描边，与品牌粉选中背景不协调；在 Light/Default 主题字典覆盖 `ListViewItemFocusVisualPrimaryBrush`（浅 #C54A6E / 深 #F2A9BB）与 `ListViewItemFocusVisualSecondaryBrush`（浅 #FBF7F3 / 深 #1B1E26），同时作用于 TreeViewItem。同一树项选中区域（图像 890,270–1265,330，选中行背景 `(245,227,233)` 保持）统计：修复前品牌色 `(197,74,110)` 仅 44 像素（左侧指示条），近黑像素 1632（其中 `(27,27,27)` 1524 为焦点框）；修复后品牌色 1510 像素（焦点框与指示条），近黑像素 149（其中 `(27,27,27)` 52）。截图 `light-tree-focus-before.png` → `light-tree-selection.png`；恢复系统主题后深色主题树项焦点框为品牌浅粉，见更新后的 `tree-selection.png`。
- **记录与待办操作按钮上下文名称**：记录卡片的按钮命名为「编辑记录：<摘录>」「删除记录：<摘录>」（换行转空格、超过 18 字加省略号），待办卡片按钮命名为「编辑待办：<标题>」「删除待办：<标题>」。UIA 实测演示数据：记录 4 条编辑/4 条删除按钮，如「编辑记录：周四下午三点，设计评审。」、「编辑记录：把每天的会议纪要自动整理成行动项，放…」、「删除记录：周四下午三点，设计评审。」；待办 3 条编辑/3 条删除按钮，如「编辑待办：给 Mochi 补一组验收截图」、「删除待办：给 Mochi 补一组验收截图」。
- **对话页自动聚焦输入框**：日常/工作视图首次加载（包括从首页或模式切换进入）及点击「新对话」后程序聚焦输入框；切换已有会话时焦点保留在会话列表。UIA 实测（窗口置前）：日常页初始 `InputBox.HasKeyboardFocus=True`，点击「新对话」后标题为「新对话」且焦点 `True`；切到工作页初始 `True`，点击「新对话」后标题为「新对话」且焦点 `True`。
- **停止生成状态与焦点恢复**：日常页与工作页点击停止后通过 `_focusComposerOnIdle` 在回合结束（`_busy=false`）时重新聚焦输入框；切换会话清除标记。使用慢速模拟服务（`slow_mock.py`）实测两页：生成中停止按钮可见且可用、发送与输入框禁用；点击停止并等待结束后发送恢复、停止按钮隐藏、输入框重新启用且 `HasKeyboardFocus=True`，界面显示「停止生成验证」与「已停止生成」。数据库确认两页新助手消息 `Status=Interrupted`，保留已生成的部分内容（以 `## 你好…Console` 开头）。
- **Ctrl+N 新建对话**：日常/工作侧栏「新对话」按钮新增 `Ctrl+N` 键盘加速键与「新对话（Ctrl+N）」悬停提示。实测（初始 3 个会话）：日常页在输入框聚焦时按 Ctrl+N，标题由「整理今天的记录」变为「新对话」且输入框保持焦点；切到工作页（原「检查示例项目结构」）按 Ctrl+N 后同样变为「新对话」并聚焦输入框；测试库会话数 3→5，新增一条日常「新对话」与一条工作「新对话」。
- **桌宠停止生成与焦点恢复**：`PetWindow.Stop_Click` 同样设置 `_focusComposerOnIdle`，在 `UpdateUi` 检测到 `_busy=false` 且展开时聚焦输入框；`Collapse` 与新建对话清除标记。用延迟放大的模拟服务（`slow_mock18.py`）实测：展开桌宠发送「桌宠停止验证」后停止按钮可用、发送与输入框禁用；点击停止后输入框恢复启用且 `HasKeyboardFocus=True`，发送恢复，停止按钮隐藏，界面出现「已停止生成」；库中新助手消息 `Status=Interrupted`。
- **提示栏与空状态实时区域**：为 17 个 `InfoBar`（桌宠、浏览器、日常/工作提示栏、首页无模型提示、记录/待办/笔记状态栏，以及模型、搜索、MCP、模板、斜杠、文件/技能/遥测、工具权限、桌宠启动设置栏）与笔记空状态 `EmptyText` 设置 `AutomationProperties.LiveSetting="Polite"`，使保存、错误、无模型或无笔记等提示成为礼貌实时区域。修改后 Debug 构建通过；用 UIA `TogglePattern` 切到笔记标签（空笔记数据）确认空状态文本「还没有笔记。点「新建笔记」，或让助手从记录里整理。」可见（`IsOffscreen=False`）。托管 UIAutomationClient 对属性 30135 返回「不支持的属性」，无法读取 `LiveSetting` 值，故屏幕阅读器端到端播报未实测，列入「尚未验证」。
- **关闭窗口到托盘前自动保存笔记草稿**：`App.OnMainWindowClosing` 在持久化窗口位置后触发静态事件 `MainWindowClosing`；`NotesView` 加载时订阅、卸载时退订，收到事件即调用 `AutoSaveDraft`。实测用 UIA 切到笔记页并选择「Mochi 使用心得」，向正文追加 `EXIT-SAVE-999` 后停留本页：发送 `WM_CLOSE` 前测试库中带标记笔记 0 条；发送 `WM_CLOSE` 后应用进程仍存活（窗口隐藏到托盘），库中带标记笔记变为 1 条，为「Mochi 使用心得」，`ContentMd` 长度 50 且包含 `EXIT-SAVE-999`。
- **首页最近会话实时刷新**：`HomeView` 加载时订阅 `SessionEventBus`，遇到 `SessionChangedEvent`、`SessionDeletedEvent`、`SessionResetEvent` 在 UI 线程刷新，卸载时退订。实测 `lastPage=home` 且桌宠可见：初始最近会话 3 条「整理今天的记录 | 桌宠对话 | 检查示例项目结构」；通过 UIA 在桌宠展开后点击「新对话」，首页无需切换页面即变为 4 条「新对话 | 整理今天的记录 | 桌宠对话 | 检查示例项目结构」。
- **删除确认框展示条目上下文**：笔记删除确认显示当前标题（空标题回退「未命名笔记」），记录删除确认显示去换行并截断到 24 字的摘录。UIA 实测：选中笔记「Mochi 使用心得」点「删除」，确认框文本为「确定删除「Mochi 使用心得」吗？」；记录页点「删除记录：周四下午三点，设计评审。」对应的删除按钮，确认框文本为「确定删除这条记录吗？\n「周四下午三点，设计评审。」」；两次均点击「取消」未删除。
- **笔记搜索无匹配保留编辑上下文**：`NotesView.Reload` 在列表为空但有非空查询且 `_editingId` 对应笔记仍存在时不调用 `BeginNew`，保留当前编辑器；清除搜索后按保留的 `_editingId` 重新选中。实测「Mochi 使用心得」（正文 36 字）追加 `SEARCH-KEEP-42` 后输入不存在关键词 `zzz-no-match`：列表为空、空状态「没有找到匹配的笔记。」可见，标题仍为「Mochi 使用心得」且正文保留标记，库中该笔记长度 51 已自动保存；清空搜索后列表恢复 3 条并仍选中「Mochi 使用心得」，正文标记仍在。
- **新对话清除会话搜索**：日常/工作页创建新会话时若会话搜索框非空会先清空。实测：日常页搜索 `zzz-no-match` 时列表为空、无匹配提示可见；点击「新对话」后搜索框为空、无匹配提示隐藏，列表为「新对话 | 整理今天的记录 | 桌宠对话 | 检查示例项目结构」，标题「新对话」；工作页同样从空列表恢复为「新对话 | 检查示例项目结构」，标题「新对话」。
- **新增笔记/记录/待办前清除搜索过滤**：笔记「新建笔记」、记录「记一条」/从剪贴板新增、待办「新建待办」先清空各自搜索框；笔记页用 `_skipNextSearchReload` 忽略程序化清空触发的延迟 `TextChanged`，清空后先 `Reload(null)` 再 `BeginNew`。实测三类页面搜索 `zzz` 出现无匹配提示后触发新增：搜索框值均为空、无匹配提示消失；笔记列表恢复 3 项且标题框为空；记录与待办均打开新增对话框。
- **引用标签移除按钮命名**：日常/工作输入区的引用与附件标签移除按钮（原内容「×」）设置 `AutomationProperties.Name="移除" + 标签文本`（即「移除引用：<标题>」/「移除附件：<文件名>」）与「移除」提示。UIA 实测：日常页输入框设为 `@` 后弹出 12 个引用项，选择「笔记｜Mochi 使用心得」生成引用标签，移除按钮名称为「移除引用：Mochi 使用心得」；触发移除后标签按钮数归零、输入框为空。
- **忙碌期间禁用日常页新对话**：`DailyView.UpdateUi` 在 `_busy` 时禁用 `NewSessionButton`，`NewSession_Click` 增加 `_busy` 拦截，与工作页一致。用 `slow_mock18.py` 实测：初始新对话按钮可用；发送「忙碌禁用新对话验证」进入生成后按钮 `IsEnabled=False`（停止按钮仍可用）；点击停止后恢复为 `True`，发送恢复且停止按钮隐藏。
- **记录与待办操作状态反馈**：记录新增、编辑、删除成功后状态栏分别显示「已记下。」「已保存。」「已删除。」；待办新增、编辑、删除成功后分别显示「已新建。」「已保存。」「已删除。」。UIA 实测：新增记录「界面反馈验证记录」后列表出现对应删除按钮且状态栏为「已记下。」；删除后按钮消失且状态栏为「已删除。」。新增待办「界面反馈验证待办」后列表出现且状态栏为「已新建。」；删除后消失且状态栏为「已删除。」。
- **浏览器面板可访问名称与刷新提示**：`BrowserPanel` 的后退/前进按钮（原内容 `←`/`→`）命名「后退」「前进」，地址框命名「地址栏」，`WebView2` 命名「浏览器内容」；点击「刷新」时若 WebView2 尚未就绪，状态栏显示「浏览器正在初始化，请稍候。」。UIA 实测（工作页切到浏览器标签）：`后退`、`前进` 为禁用按钮，`地址栏` 为可用 Edit，`浏览器内容` 为可用 Pane，`刷新`、`前往` 为可用按钮，均可见；未就绪提示未单独触发验证。
- **关闭保存后刷新笔记列表**：`SaveDraftOnClose` 在 `AutoSaveDraft()` 成功后调用 `Reload(_editingId)`，窗口隐藏到托盘期间已保存的新标题立即反映在列表中。实测：将「Mochi 使用心得」改名为「Mochi 关闭保存标题」并追加 `CLOSE-RETITLE-49`，关闭前列表仍为旧标题；发送 `WM_CLOSE` 后窗口隐藏，库中标题变为新标题且正文长度 53、含标记；再次启动 `Mochi.exe` 激活已有实例（进程数保持 1、窗口可见）后，列表首项与标题框均为「Mochi 关闭保存标题」。
- **待办完成状态切换反馈**：`TodosView` 的复选框点击后状态栏显示「已完成待办。」或「已恢复为未完成。」。UIA 实测：切到待办页勾选「待办：给 Mochi 补一组验收截图」（`ToggleState` Off→On）后状态栏为「已完成待办。」；再次切换（On→Off）后状态栏为「已恢复为未完成。」。
- **浏览器初始化失败提示**：`BrowserPanel` 记录 `_initError`；未就绪时 `ShowNotReady()` 在未失败时提示「浏览器正在初始化，请稍候。」，失败后提示「浏览器不可用：<原因>」，`Navigate` 与 `Refresh_Click` 共用。正常环境实测：切到浏览器标签后 UIA 调用「刷新」「前往」均成功。设置 `WEBVIEW2_BROWSER_EXECUTABLE_FOLDER=C:\no-such-webview2-folder` 模拟初始化失败时，打开面板状态栏显示「浏览器不可用：Object reference not set to an instance of an object.」，调用「前往」后仍显示同一不可用警告（不再提示「正在初始化」）；该失败场景下 UIA 对「刷新」的 Invoke 返回 0x8000000E，未通过该按钮单独触发，刷新处理与「前往」共用 `ShowNotReady`。
- **消息操作按钮提示**：`MessageView` 的省略号按钮除名称「消息操作 <序号>」外，新增 `ToolTipService.ToolTip="消息操作"` 与 `AutomationProperties.HelpText="消息操作"`。UIA 实测演示会话中 4 个按钮「消息操作 1..4」的 `HelpText` 均为「消息操作」；悬停提示依赖实际指针悬停，未单独验证。
- **记住日常页上次标签**：`DailyView` 在 `ShowChatView`/`ShowDataView` 写入 `settings.dailyTab`（`chat`/`records`/`notes`/`todos`），加载时若没有指定 `_initialSessionId` 且值为三个数据标签之一则恢复；从首页最近会话进入（带 `_initialSessionId`）时不恢复。UIA 实测：初始对话标签 On；切到笔记标签后数据库 `dailyTab="notes"`，切到首页再点「日常模式」，笔记标签仍为 On、对话 Off、`NotesList` 存在；切回对话后 `dailyTab="chat"`，笔记列表消失。
- **记住工作页上次面板**：`WorkView.ShowPanel` 将 `files`/`browser` 写入 `settings.workPanel`，加载时在未指定会话时恢复浏览器面板。UIA 实测：初始文件标签 On；切到浏览器后 `workPanel="browser"` 且 `地址栏` 可见；切到首页再点「工作模式」返回，浏览器标签仍 On、文件标签 Off、`地址栏` 可见；切回文件标签后 `workPanel="files"`、`Tree` 存在。
- **记住设置页上次分区**：`SettingsView` 切分区时写入 `settings.settingsSection`，加载时按保存的键选择分区（未找到时回退到第一项）。UIA 实测：首次打开设置页为「模型配置」（`配置名称` 存在、`settingsSection="models"`）；选择「桌宠、快捷键与启动」后 `发送键` 存在、模型表单消失、`settingsSection="petstartup"`；切到首页再打开设置页后该分区仍选中，`发送键` 存在、`配置名称` 不存在。
- **点击侧栏当前会话返回对话**：日常页侧栏会话列表启用 `IsItemClickEnabled` 与 `ItemClick` 处理，在记录/笔记/待办标签页点击当前已选会话时调用 `ShowChatView`。UIA 实测：切到笔记标签（`NotesList` 存在），当前会话项「整理今天的记录」支持 `InvokePattern`；触发后 `NotesList` 消失、`ChatTab=On`、`MessagesScroll` 存在、标题仍为「整理今天的记录」。
- **记住工作页日常会话开关**：`WorkView` 将「日常会话」开关写入 `settings.workDailySessions`，未指定会话进入时恢复；新建工作会话或切换工作区时写回 `false`。UIA 实测：初始 Off、列表仅「检查示例项目结构」；打开后 On、列表为「整理今天的记录 | 桌宠对话」、`workDailySessions=true`；回首页再进工作页仍为 On 且显示上述列表；关闭后 Off、列表恢复「检查示例项目结构」、`workDailySessions=false`。
- **浏览器空地址提示与本地页面导航**：`BrowserPanel.Navigate` 在地址为空时于状态栏提示「请输入网址。」。`PrintWindow` 截图（`browser-empty-url.png`，1280×820）显示地址栏下方信息栏「请输入网址。」；状态栏移到工具栏与 WebView2 之间后，UIA 实测 `StatusBar` 文本为「信息图标||请输入网址。」且 `IsOffscreen=False`。另用 `python -m http.server 8766` 提供本地 `index.html` / `page2.html`，在 UIA 中依次输入 `http://127.0.0.1:8766/` 与 `http://127.0.0.1:8766/page2.html` 并触发「前往」：第二次加载后「后退」可用，触发后退后地址栏回到根路径且「前进」可用；WebView2 文档正文未出现在主窗口 UIA 文本中，页面加载以地址栏与前进/后退状态验证，未做页面像素校验。
- **代码块复制按钮帮助文本**：`MarkdownView` 为代码块复制按钮设置 `HelpText`，包含语言与首行摘录（无语言用「代码」，首行超过 24 字加省略号），并增加「复制代码」悬停提示；按钮名称仍为「复制」/「已复制」，原有复制反馈不变。UIA 实测 `data-ui-test` 会话中代码块按钮 `HelpText` 为「复制 csharp 代码：Console.WriteLine("hi");」；悬停提示未单独做指针悬停验证。
- **浏览器状态栏移到工具栏下方**：`BrowserPanel` 的 `InfoBar` 从 WebView2 之后移到工具栏与 WebView2 之间；地址为空触发提示后 UIA 可读到 `StatusBar` 文本「信息图标||请输入网址。」且 `IsOffscreen=False`，`browser-empty-url.png` 同步更新为新布局截图（信息栏在地址栏下方）。
- **重复点击当前导航不重建页面**：`MainWindow` 的首页/日常/工作/设置导航处理在当前 `_activePage` 与目标一致时只调用 `UpdateNav` 恢复 ToggleButton 选中态并返回，不调用对应的 `Show*`。UIA 实测：打开设置页后在「配置名称」输入「未保存草稿61」；再次触发 `SettingsNav`（TogglePattern 先取消再触发 Click）后 `SettingsNav=On`、输入值仍为「未保存草稿61」且表单存在；切到首页后 `DailyButton` 存在、`SettingsNav=Off`。
- **日常页记住上次选中会话**：`SelectSession` 写入 `settings.lastDailySession`，`InitializeContent` 在未指定会话或指定会话不存在时按该 id 恢复，找不到回退第一项。UIA 实测（演示数据）：初始标题与选中项均为「整理今天的记录」；选择「桌宠对话」后标题/选中项变为「桌宠对话」、数据库 `lastDailySession` 指向该会话；打开设置点「返回」后仍为「桌宠对话」；重启应用（`lastPage=daily`）后仍为「桌宠对话」。
- **工作页记住上次选中会话**：`SelectSession` 写入 `settings.lastWorkSession`，`InitializeContent` 未指定会话时在刷新后的会话列表中找到该 id 就选中，否则回退第一项。UIA 实测（演示数据）：初始标题/选中项为「检查示例项目结构」、日常会话开关 Off；打开开关后选中「整理今天的记录」；选择「桌宠对话」后标题/选中项为「桌宠对话」、`lastWorkSession` 指向该会话；打开设置点「返回」后仍为「桌宠对话」且开关 On；重启（`lastPage=work`）后同样保持。
- **文件树按文件名筛选**：`FilePanel` 在目录树上方增加 `筛选文件` 输入框；输入筛选词时递归枚举工作区（最多扫描 40000 项、返回 300 项匹配，忽略不可访问项），以相对路径列出匹配文件；无匹配显示「（无匹配文件）」，清空恢复目录树。UIA 实测（`data-worksession-test` 工作区）：初始树为 `ws-demo | docs | src | .gitignore | README.md`（5 项）；输入 `README` 后为 `ws-demo | README.md`（2 项），`README.md` 项支持 `InvokePattern`，触发后预览标题为「README.md · 184 B」；输入 `no-such-file-zz64` 后为 `ws-demo | （无匹配文件）`；清空后恢复 5 项原列表。
- **待办按状态筛选**：`TodosView` 工具栏提供「全部」「未完成」「已完成」「已逾期」四个 `ToggleButton`（名称「全部待办」「未完成待办」「已完成待办」「已逾期待办」），与搜索词叠加过滤卡片；「已逾期」只列出未完成且 `DueDate` 早于当前时间的待办，筛选下没有待办时显示对应空状态，选中状态由 `UpdateFilterButtons` 恢复。UIA 实测（演示数据 3 条未完成）：初始全部 On、3 张卡片；切到已完成后 0 张、`EmptyText="还没有已完成的待办。"`、按钮仍为 On（再次触发也不会取消选中）；切到未完成后 3 张；勾选第一条待办后未完成列表剩 2 张且状态栏「已完成待办。」；切到已完成后显示 1 张且该复选框 `On`；切回全部后 3 张（含已完成项），全部按钮 On。
- **待办到期日**：待办对话框新增「待办到期日」输入，按本地日末 23:59:59 写入 `DueDate`；卡片元信息显示「截止 yyyy-MM-dd」，未完成且已过期时追加「（已逾期）」。UIA 实测：新建「带到期日的待办」、到期日 `2020-01-01` 后卡片数 3→4，元信息为「12-20 10:09 · 截止 2020-01-01（已逾期）」，数据库 `DueDate=1577894399000`；点「编辑待办：带到期日的待办」时输入框预填 `2020-01-01`，清空保存后卡片不再显示截止信息、数据库 `DueDate=NULL`。格式不符时的内联校验见下条。
- **助手待办工具支持到期日**：`todos_create` 增加可选 `dueDate`（`yyyy-MM-dd`，按本地日末存储），`todos_update` 增加 `dueDate`（留空不改，`-` 清除，非法日期返回「错误：到期日格式应为 yyyy-MM-dd。」），`todos_list` 输出「到期=yyyy-MM-dd」，未完成且已过期时追加「（已逾期）」。新增 Core 单元测试 `TodoToolsHandleDueDate`：创建 `2026-12-31` 后本地到期时间为 `23:59`、列表含「到期=2026-12-31」；非法 `2026/12/31` 不新增；`todos_update` 传 `-` 后 `DueDate=null`；Core 测试 50/50 通过。
- **记录按日期范围筛选**：`RecordsView` 工具栏新增「全部」「今天」「近 7 天」三个 `ToggleButton`（名称「全部记录」「今天记录」「近七天记录」），与搜索词叠加，按本地日期过滤；无结果时显示对应空状态。UIA 实测（演示数据 4 条均为 12-19）：初始全部 On、4 张卡片；切到今天为 0 张、`EmptyText="今天还没有记录。"`；切到近 7 天为 4 张；保持今天筛选点「＋ 记一条」新增「今天新增的记录」后为 1 张、状态栏「已记下。」；搜索无匹配词后为 0 张、`EmptyText="没有找到匹配的记录。"`，清空搜索恢复 1 张；切回全部后 5 张、全部按钮 On。
- **待办已逾期筛选**：筛选栏新增「已逾期」`ToggleButton`（名称「已逾期待办」），只列出未完成且 `DueDate` 早于当前时间的待办；没有结果时显示「没有逾期的待办。」。UIA 实测：初始 3 条无到期日待办，「全部」On；切到「已逾期」后 0 张、空状态「没有逾期的待办。」；保持该筛选新建「逾期待办」（到期日 `2020-01-01`）后显示 1 张、状态栏「已新建。」；再次触发「已逾期」仍为 On 且 1 张；勾选完成后该筛选下 0 张、「已完成待办。」，切到「已完成」显示该条 `On`，切到「全部」显示 4 张，再切回「已逾期」仍为 0 张（已完成的不计入）。
- **待办按到期日排序**：`TodosView` 在筛选后对非「已完成」列表将未完成待办按 `DueDate` 升序排序（无到期日排后），同到期日按 `CreatedAt` 倒序；「全部」中已完成项按完成时间倒序接在未完成项之后，「已完成」按完成时间倒序。UIA 实测：在 3 条无到期日待办上新增 `2999-12-31` 的「未来到期」与 `2020-01-01` 的「逾期待办」后，全部与未完成列表顺序均为「逾期待办 | 未来到期 | 给 Mochi 补一组验收截图 | 复盘今天的工作流 | 整理本周的会议纪要」；将「逾期待办」勾选完成后，全部列表变为「未来到期 | 给 Mochi 补一组验收截图 | 复盘今天的工作流 | 整理本周的会议纪要 | 逾期待办[已完成]」。
- **待办到期日快捷按钮**：待办对话框的到期日输入下方提供「今天」「明天」「清除」按钮（名称「到期日设为今天」「到期日设为明天」「清除到期日」）。UIA 实测（系统日期 2026-12-20）：新建「快捷到期待办」，点「到期日设为明天」后输入为 `2026-12-21`，点「到期日设为今天」变为 `2026-12-20`，再点明天保存后卡片显示「截止 2026-12-21」且无逾期标记；点「编辑待办：快捷到期待办」预填 `2026-12-21`，点「清除到期日」输入清空、保存后卡片不再显示截止信息。
- **工具权限按名称或说明筛选**：`ToolPoliciesSettingsView` 在说明文字下增加「搜索工具」输入框，`BuildRows` 按名称/说明（`OrdinalIgnoreCase`）过滤内置与动态工具，无匹配时显示「没有找到匹配的工具。」。UIA 实测：初始 39 个「… 权限」下拉；输入 `todos` 后剩 4 个（`todos_list`、`todos_create`、`todos_update`、`todos_delete`）；在筛选结果中展开 `todos_create 权限` 选择「拒绝」，状态栏显示「已将 todos_create 设为拒绝。」且下拉值为「拒绝」；输入 `no-such-tool-zz` 后 0 个下拉并显示「没有找到匹配的工具。」；清空后恢复 39 个。
- **待办到期日内联校验**：到期日非空且不符合 `yyyy-MM-dd` 时，输入下方显示错误提示「到期日格式应为 yyyy-MM-dd，例如 2026-01-31。」（`MochiPalette.Error`）并禁用对话框「保存」；标题为空或日期非法均不可保存，改正后恢复。UIA 实测：新建「日期校验待办」并填 `2026/13/40` 后「保存」`IsEnabled=False`、错误文本可见（`IsOffscreen=False`）、标题值仍为「日期校验待办」；改为 `2026-01-02` 后「保存」`IsEnabled=True`、错误文本消失，保存后卡片数 3→4、元信息含「截止 2026-01-02（已逾期）」、状态栏「已新建。」。
- **交互卡片必答提示**：`MessageView.BuildCard` 中缺少必答项点击「提交」时显示「请回答所有必答问题。」；选项事件调用 `clearRequiredError`，补齐全部必答项后自动隐藏提示，提交时仍保留校验。用 `mock_openai.py` 在 `127.0.0.1:8765` 提供「显示卡片」回复，UIA 实测：卡片出现后存在「提交」按钮与 4 个单选项；空选提交后错误文本可见（`IsOffscreen=False`）；仅选「浅色 — 明亮」时错误仍可见；再选「确认」后错误文本不再存在；点击「提交」后卡片显示「已回答」且不再有提交按钮。
- **记录范围与待办筛选状态保持**：`RecordsView.Range_Click` 写入 `settings.recordsRange`（`all`/`today`/`week`），`TodosView.Filter_Click` 写入 `settings.todosFilter`（`all`/`open`/`done`/`overdue`），两者在 `OnLoaded` 读取并恢复按钮选中态（未知值回退 `all`）。UIA 实测：初始待办全部 On；切到「已完成」后 `todosFilter="done"`；切到笔记再回待办仍为「已完成」On；切到记录设「今天」后 `recordsRange="today"`；在待办与记录间切换各自保持；重启应用（`dailyTab=records`）后记录仍为「今天」On、空状态「今天还没有记录。」，切到待办仍为「已完成」On。
- **设置列表空状态**：模型配置、子代理模板与 MCP 服务三个设置列表无条目时分别显示「还没有模型配置。点「新建」添加。」「还没有子代理模板。点「新建」添加。」「还没有 MCP 服务。点「新建」或「导入 JSON」添加。」，`RefreshList` 按条目数切换 `EmptyText` 可见性。UIA 实测：演示数据无 MCP 服务，打开 MCP 分区后空状态可见（`IsOffscreen=False`），切到模型配置分区（有 1 个配置）该空状态不出现；清空 `provider_profiles` 的数据打开模型配置分区后显示「还没有模型配置。点「新建」添加。」且表单标题为「新建模型配置」；模板默认在启动时补齐 3 个（`AgentTemplateStore.EnsureDefaults`），删除至空时 `EmptyText` 可见（见下方模板删除空状态条目）。
- **卡片提交失败恢复路径修复**：`DailyView`、`WorkView`、`PetWindow` 的 `HandleCardAnswerAsync` 原先捕获 `AnswerCardAsync` 异常后未重新抛出，导致 `MessageView.BuildCard` 的失败分支（显示「提交失败：<原因>」并恢复「提交」与选项可用）不可达；现改为直接 await 让异常回到卡片。用 `mock_openai.py` 回归成功路径：填齐必答项后提交，卡片显示「已回答」且提交按钮消失；失败注入未做 UI 复验。
- **卡片提交失败与重试**：用外部 Python 连接对 `mochi.db` 执行 `BEGIN IMMEDIATE` 持有写锁（脚本持有约 40 秒），在「选择主题」卡片填齐必答项后点击「提交」，UIA 测得约 7 秒后卡片显示「提交失败：SQLite Error 5: 'database is locked'.」，`提交` 与「浅色 — 明亮」单选项均恢复 `IsEnabled=True`；释放写锁后再次点击「提交」，卡片显示「已回答」且提交按钮消失。
- **文件筛选上限提示**：`FilePanel` 匹配达到 300 项或扫描到 40000 项时在筛选框下方显示 `FilterNote`（「仅显示前 300 项匹配。」/「扫描到 40000 项后停止，结果可能不完整」）；普通筛选、无匹配与清空时不显示。UIA 实测：在含 305 个 `match-*.txt` 的工作区输入 `match`，树中出现 `match-001.txt` 等，提示文本为「仅显示前 300 项匹配。」且 `IsOffscreen=False`（虚拟化下 UIA 枚举到 91 个 TreeItem）；输入 `match-001` 时树为根节点与 `match-001.txt` 且无提示；输入 `zzz-not-found` 显示「（无匹配文件）」且无提示；清空后无提示。扫描 40000 项上限的提示仅代码路径，未构造该规模数据实测。
- **动态空状态与筛选提示实时区域**：为 9 处文本增加 `AutomationProperties.LiveSetting="Polite"`：记录与待办 `EmptyText`、日常与工作 `SessionEmptyText`、首页 `EmptyRecents`、文件面板 `FilterNote`、模型/MCP/模板设置 `EmptyText`；界面中 `LiveSetting` 共 27 处。Debug 构建通过；与既有 LiveSetting 相同，托管 UIA 读取该属性仍受限，屏幕阅读器端到端播报未单独验证。
- **`web_fetch` 真实抓取与符号链接边界测试**：`WebFetchFetchesLocalHttpPage` 在 `127.0.0.1` 启动临时 `TcpListener` 返回 HTML，调用 `web_fetch` 得到「状态码：200 OK」「本地页」「LOCAL-HTTP-OK」；`SymlinkOutsideRootIsNotInsideAllowedRoots` 创建指向根外 `secret.txt` 的符号链接，`PathPolicy.IsInsideAllowedRoots(link)` 与相对路径 `link.txt` 均为 false，`Resolve` 返回根外真实路径。Core 测试 52/52 通过；未访问公网 URL。
- **未保存笔记草稿可确认舍弃**：`NotesView.Delete_Click` 在 `_editingId` 为空且编辑器有内容时弹出「舍弃草稿」确认框（主按钮「舍弃」、关闭「取消」），确认后 `BeginNew()` 并提示「已舍弃草稿。」；空草稿仍提示「先选择一篇已保存的笔记。」。UIA 实测：初始 3 篇笔记，点「＋ 新建笔记」并输入标题「临时草稿」（列表仍 3 篇）；点「删除」出现「舍弃」「取消」；点「取消」标题仍为「临时草稿」；再次点「删除」并点「舍弃」后标题清空、状态栏「已舍弃草稿。」、列表仍 3 篇；再次点「删除」显示「先选择一篇已保存的笔记。」且无舍弃确认框。
- **会话置顶与取消置顶**：日常页与工作页会话标题栏新增 `PinButton`（初始名称「置顶」，置顶后改为「取消置顶」并切换图标），`Pin_Click` 反转 `Pinned`、`UpdateSession` 保存、发布 `SessionChangedEvent`，提示栏显示「已置顶会话。」/「已取消置顶。」；列表项元信息加「置顶 · 」前缀。UIA 实测（演示数据 3 个会话）：初始列表「整理今天的记录 | 桌宠对话 | 检查示例项目结构」；选中第三个会话并点「置顶」后按钮名为「取消置顶」、提示「已置顶会话。」、列表为「检查示例项目结构 | 整理今天的记录 | 桌宠对话」、列表文本含「置顶 · 」、数据库该行 `Pinned=1`；点「取消置顶」后按钮名恢复「置顶」、列表恢复原顺序、置顶文本消失、数据库 `Pinned=0`；切到工作页点「置顶」后按钮名「取消置顶」、列表文本含「置顶 · 」、「已置顶会话。」可见。
- **置顶会话的列表标记与帮助文本**：`DailyView`/`WorkView` 的 `BuildSessionItem` 在 `Pinned` 时设置列表项 `HelpText="已置顶"`，`HomeView` 最近会话元信息以「置顶 · 」开头并对置顶项设置 `HelpText="已置顶"`。UIA 实测（`data-pin-test` 中工作会话已置顶）：工作页会话项「检查示例项目结构」`HelpText="已置顶"`、列表文本含「置顶 · 12-19 21:48 · 工作」；首页最近会话首项「检查示例项目结构」`HelpText="已置顶"`，其余两项 `HelpText` 为空，元信息为「置顶 · 工作模式 · 12-19 21:48」。
- **已完成待办按完成时间排序与显示**：`TodosView` 对「已完成」及「全部」中的完成项按 `CompletedAt` 倒序排列，已完成卡片元信息显示「完成于 MM-dd HH:mm」。UIA 实测：先完成「给 Mochi 补一组验收截图」，约 0.9 秒后完成「复盘今天的工作流」；「全部」顺序为「整理本周的会议纪要 | 复盘今天的工作流[On] | 给 Mochi 补一组验收截图[On]」，「已完成」顺序为「复盘今天的工作流 | 给 Mochi 补一组验收截图」，两条元信息均含「完成于 12-20 12:26」；「未完成」仅「整理本周的会议纪要」。
- **通用设置白名单/技能目录空状态**：`GeneralSettingsView` 的「白名单目录」「额外技能目录」列表为空时显示「还没有白名单目录。」/「还没有额外技能目录。」，`RefreshList` 随条目变化切换可见性。UIA 实测（`data-demo`）：设置页选中「文件、技能与遥测」后两条文本均可见；非空隐藏分支仅代码/编译确认。
- **记录与待办新建取消保留搜索、保存后清空**：`RecordsView`/`TodosView` 的 `Add_Click` 不提前清空 `SearchBox`，改为 `EditAsync` 保存新条目成功后清空（取消或编辑已有条目不清空）。UIA 实测（`data-uipolish-test`）：记录页搜索「桌宠」筛出 1 张卡片，点「＋ 记一条」再点「取消」后搜索框仍为「桌宠」且卡片 1 张；再次新建并保存「临时记录 新」后搜索框清空、卡片 5 张；待办页搜索「整理」筛出 1 张，点「＋ 新建待办」再点「取消」后搜索框仍为「整理」且卡片 1 张；再次新建并保存「临时待办测试」后搜索框清空、卡片 4 张。
- **模板删除与空状态**：`TemplatesSettingsView` 删除确认框标题「删除模板」，删除后列表不再选中条目并显示状态「已删除。」。UIA 实测（`data-templatedelete-test` 初始 3 个默认模板）：点「删除」后点「取消」列表仍为「资料调研 | 代码审查 | 测试设计」；随后每次重新选中首项并确认删除，列表依次剩「代码审查 | 测试设计」「测试设计」、空；列表为空时「还没有子代理模板。点「新建」添加。」可见（`IsOffscreen=False`）。
- **README 功能说明同步**：更新日常模式、会话与输入、工具权限、文件面板与测试段，写入记录/待办筛选与到期日、会话置顶与搜索、工具搜索、文件筛选上限及 52 个 Core 测试；仅文档更新。
- **新建待办时重置排除性筛选**：待办页在「已完成」或「已逾期」筛选下保存新待办后，将筛选设为 `all`、写回 `settings.todosFilter`，同步按钮并重新加载。UIA 实测（`data-todonewfilter-test` 预设 `todosFilter="done"`、3 条未完成待办）：初始「已完成」Toggle `On`、「全部」`Off`、无待办复选框；新建「新的待办测试」保存后「已完成」`Off`、「全部」`On`，复选框为「待办：新的待办测试 | 待办：给 Mochi 补一组验收截图 | 待办：复盘今天的工作流 | 待办：整理本周的会议纪要」，数据库 `todosFilter="all"`、todos 4 条。
- **搜索状态下切换工作区不误建会话**：`WorkView.ActivateWorkspace` 切换后清空 `SearchBox` 并刷新列表，使目标工作区已有会话正常参与 `FirstSessionId` 选择。UIA 实测（`data-workspacesearch-test`：工作区「Mochi 示例项目」有「检查示例项目结构」，「Beta 工作区」有「会议准备」）：初始标题与列表为「检查示例项目结构」；在「搜索会话」输入「整理」后列表为空并显示「没有找到匹配的会话。」；展开「工作区选择」选择「Beta 工作区」后搜索框清空，标题与列表变为「会议准备」，数据库仍为 4 个会话（无新增「新对话」），`workWorkspaceId` 为 `ws-beta`。
- **长会话标题保留完整提示**：日常页与工作页统一通过 `SetTitle` 更新 `TitleText.Text`、`ToolTipService.ToolTip` 与 `AutomationProperties.HelpText`（会话加载、`SessionChangedEvent`、重命名与空状态标题）。UIA 实测（`data-longtitle-test` 会话标题 57 字）：工作页与日常页的 `TitleText` 的 `Name` 与 `HelpText` 长度均为 57、内容相同且以完整长标题开头。悬停 ToolTip 的视觉显示未在锁屏下实测。
- **截断文本的完整提示**：`FilePanel.RootText` 经 `SetRootText` 同步设置 `ToolTipService.ToolTip` 与 `HelpText`；日常/工作实际会话列表项、首页最近会话项与笔记列表项 `ToolTip` 为会话/笔记完整标题；日常/工作输入区引用和附件标签 `ToolTip` 为完整「引用：…」「附件：…」文本。UIA 实测（`data-roottext-test`）：文件面板 `RootText` 的 `Name` 与 `HelpText` 均为完整路径 `C:\Users\tzf\Desktop\SAST-WoC\_scratch\ws-demo`；列表项与标签的 ToolTip 悬停显示未在锁屏下实测。
- **设置列表完整提示**：`ModelsSettingsView`、`McpSettingsView`、`TemplatesSettingsView`、`SlashSettingsView` 与 `GeneralSettingsView` 的列表项 `ToolTip` 设为完整显示标签（模型配置含默认星标、MCP 含传输方式与停用状态、斜杠命令含「内置」、目录为完整路径）。Debug 构建通过；设置冒烟 9 个分区全部加载且列表项可访问名称保持完整；悬停 ToolTip 显示未在锁屏下实测。
- **设置分区切换保留未保存草稿**：`SettingsView` 以 `_sectionViews` 按 key 缓存分区控件；Models/MCP/Templates/Slash/General 的 `Loaded` 初始化增加 `_initialized` 守卫，避免重新挂载时 `RefreshList` / `BeginNew` / `LoadAll` 覆盖表单。UIA 实测：模型配置「配置名称」填「未保存模型草稿90」→ MCP 服务 → 返回仍为「未保存模型草稿90」；子代理模板「模板描述」填「未保存模板描述90」→ 斜杠命令 → 返回仍为「未保存模板描述90」；文件、技能与遥测「默认工作目录」填 `Z:\草稿目录90` → 工具权限 → 返回仍为 `Z:\草稿目录90`。
- **未发送输入草稿按会话保留**：`DailyView`/`WorkView` 使用静态 `ComposerDrafts` 按会话 ID 保存 `InputBox` 文本，`InputBox_TextChanged` 写入（空白移除），`LoadChat` 时恢复并抑制斜杠/引用菜单；发送清空输入框即清除草稿。UIA 实测（`data-draft-test`）：日常「整理今天的记录」输入「日常草稿96」→ 切首页 → 点「日常模式」返回仍为「日常草稿96」；切到「桌宠对话」输入为空，输入「桌宠草稿96」后切回「整理今天的记录」恢复「日常草稿96」，再切「桌宠对话」恢复「桌宠草稿96」；清空该草稿后切换会话再回来为空；工作页输入「工作草稿96」→ 首页 → 工作模式返回仍为「工作草稿96」。进程内草稿不跨重启保存。
- **待发送引用按会话保留**：`DailyView`/`WorkView` 新增静态 `ReferenceDrafts`/`AttachmentDrafts`，`RebuildComposerChips` 前调用 `SyncPendingDrafts` 同步当前会话列表，`LoadChat` 用 `RestorePendingDrafts` 恢复；移除标签或发送清空后同步移除。UIA 实测（`data-refdraft-test`）：日常「整理今天的记录」输入 `@` 并选「笔记｜Mochi 使用心得」，标签移除按钮「移除引用：Mochi 使用心得」出现且输入框清空；切首页再回日常标签仍在；切到「桌宠对话」无该标签，添加「笔记｜周会纪要 · 12 月 19 日」后切回「整理今天的记录」仅保留 Mochi 引用，再切「桌宠对话」仅保留周会引用；点「移除引用：周会纪要 · 12 月 19 日」后切换会话再回标签未恢复。附件列表共用同一同步/恢复路径，未单独 UI 实测。
- **搜索状态下删除当前会话不误建会话**：日常页与工作页 `EnsureValidSelection` 在删除当前会话后先清空会话搜索框再刷新并选择。UIA 实测：日常数据（`data-deletesearch-test`）搜索「检查」（会话搜索也匹配消息内容，列表为「整理今天的记录 | 检查示例项目结构」），删除当前「整理今天的记录」后搜索框清空、列表为「桌宠对话 | 检查示例项目结构」且标题为「桌宠对话」，数据库剩 2 个会话；工作页数据（`data-workdeletesearch-test`，工作区含「检查示例项目结构」与「评审准备」）搜索「检查」仅剩当前项，删除后搜索框清空、列表与标题为「评审准备」，数据库 3 个会话且无新增「新对话」。
- **切换工作区清空文件筛选**：`FilePanel.SetWorkspace` 在切换工作区时清空 `FilterBox` 再加载目录树。UIA 实测（`data-filefilterswitch-test`，从空目录 Beta 工作区切到 `ws-demo`）：Beta 中筛选「foo」显示根节点与「（无匹配文件）」（2 个 TreeItem）；切换「Mochi 示例项目」后筛选框清空、无匹配占位消失，TreeItem 为 `ws-demo | docs | src | .gitignore` 等 5 项。
- **发送后输入与引用草稿清空**：发送清空 `InputBox` 与待发送引用/附件后，经 `InputBox_TextChanged` 与 `RebuildComposerChips` 的同步路径移除当前会话草稿。UIA 实测（`data-draftsend-test`，本地 mock 8765）：添加引用「Mochi 使用心得」并输入「草稿发送验证100」，点「发送」后收到测试回复，输入框为空且引用标签消失；切换到「桌宠对话」再切回「整理今天的记录」，输入框仍为空且引用未恢复。
- **卡片与到期日错误文本实时区域**：`MessageView.BuildCard` 的 `error`（必答缺失/提交失败）与 `TodosView` 的 `dueError`（到期日格式）在代码中调用 `AutomationProperties.SetLiveSetting(..., AutomationLiveSetting.Polite)`；界面 `LiveSetting` 共 29 处（27 处 XAML 与 2 处代码）。Debug 构建 0 警告 0 错误；托管 UIA 对属性 30135 仍不支持，屏幕阅读器端到端播报未独立验证。
- **碎片记录卡片复制按钮**：记录卡片新增「复制」按钮（可访问名称「复制记录：<摘录>」），点击调用 `ClipboardService.WriteText(fragment.Text)` 并提示「已复制记录。」，失败提示「复制失败：<原因>」。UIA 实测（`data-recordcopy-test`）：4 张记录卡片均出现「复制记录：…」按钮（首个「复制记录：周四下午三点，设计评审。」）；锁屏会话下系统剪贴板不可写，点击目标按钮后状态栏显示「复制失败：无法写入剪贴板」且应用未崩溃。`ClipboardService.WriteText` 成功写入与剪贴板内容在锁屏环境无法验证。
- **会话模型配置失效时回退默认模型**：`ChatRunner.ResolveProfile` 在会话 `LastModelProfileId` 或指定配置不存在时回退到 `defaultModelProfileId`（存在有效默认配置时），`RunTurnAsync` 解析后写回会话 `LastModelProfileId`；审批恢复、重新生成/分叉与 Harness 状态查询共用该解析。新增 Core 测试 `StaleModelProfileFallsBackToDefault`：把会话 `LastModelProfileId` 设为 `missing-profile` 后运行，助手回复「回退成功」，助手消息与会话的模型配置均变为默认 `host.Profile.Id`；Core 测试 53/53。UI 端未单独复验（日常/工作模型选择器本就会回退默认，桌宠与默认模型查询受益）。
- **工具权限全部恢复默认**：`ToolPoliciesSettingsView` 工具栏新增 `ResetAllButton`「全部恢复默认」，仅 `ListOverrides().Count > 0` 时可用；点击弹「恢复默认工具权限」确认框（「恢复默认」/「取消」），确认后逐项 `_services.ToolPolicies.SetOverride(name, null)`、`BuildRows` 并提示「已恢复全部默认权限。」。UIA 实测（`data-policyreset-test` 预置 `web_fetch=Deny` 与动态 `mcp__srv__x=Allow`）：初始按钮可用、动态工具行存在；点按钮后出现「取消」「恢复默认」，点「取消」后数据库两条覆盖仍在且按钮仍可用；再次点击并确认后按钮禁用、`mcp__srv__x` 行消失、状态栏「已恢复全部默认权限。」、数据库 `tool_policies` 0 行。
- **数据统计刷新与模板/MCP 计数**：`DataSettingsView.LoadStats` 文本加入「模板 N · MCP 服务 N」，并在 `Loaded` 时重新刷新统计。UIA 实测（`data-datastats-test`）：打开设置「数据」分区显示「会话 3 · 消息 10 · 笔记 3 · 待办 3 · 碎片 4 · 模板 3 · MCP 服务 0」；切到「子代理模板」删除当前模板（数据库剩 2）后切回「数据」，文本变为「会话 3 · 消息 10 · 笔记 3 · 待办 3 · 碎片 4 · 模板 2 · MCP 服务 0」，数据库 `agent_templates` 2 行。
- **设置内容区边距**：`SettingsView.xaml` 右侧内容卡片 `Border` 的 `Padding` 从 `4` 调整为 `24,20,24,20`，模型、搜索、MCP、模板、斜杠、通用、工具权限、桌宠启动与数据 9 个分区共用同一外壳。解锁桌面后重新截图核对（1266×813）：模型配置页标题与表单距内容卡片左/上边缘 24/20px，`docs/images/settings.png` 已更新；设置冒烟 9 个分区全部加载。
- **设置页布局统一**：9 个设置分区统一为 18px 标题 + 12px 说明页头、页头下的 `InfoBar`、`MaxWidth=720` 内容区；模型/MCP/模板/斜杠命令为 300px 列表栏（12px 灰色列表标题）+ 20px 间距 + 16px 表单标题，单列页与右侧表单宽度统一为 720；通用/桌宠/数据页补说明文字，表单字段间距统一为 8。用 `PrintWindow` 截取 9 个分区（1266×813）逐页核对，页头、边距、字段宽度与按钮位置一致；设置冒烟 9/9 分区加载，Debug 构建 0 警告 0 错误；`docs/images/settings.png` 更新为统一后的模型配置页。
- **工作视图文件/浏览器面板视觉整理**：侧栏「文件 / 浏览器」改为等宽分段标签，内容卡片 `CornerRadius=16`、`Padding=12`；`FilePanel` 头部改为文件夹图标 + 根目录名（完整路径保留 ToolTip/HelpText），刷新/资源管理器改为图标按钮并保留 Automation Name「刷新」「资源管理器」，筛选框占位改为「筛选文件名」，无工作区/目录不存在/空目录显示空状态；`BrowserPanel` 后退/前进/刷新改为图标按钮（保留名称），地址栏圆角，「前往」使用柔和强调按钮，新增「输入网址开始浏览」空状态并在导航后隐藏。UIA 实测：`data-panelnoworkspace-test` 的 `RootText` 为「未选择工作区」且 EmptyText「选择一个工作区后查看文件」存在；`data-panelstyle-test` 的 `RootText` 为「ws-demo」、HelpText 为完整 `C:\Users\tzf\Desktop\SAST-WoC\_scratch\ws-demo`，文件树正常加载，刷新/资源管理器/后退/前进/刷新按钮名称存在；浏览器空地址点「前往」提示「请输入网址。」，地址栏填入 `http://127.0.0.1:8765/` 点「前往」后地址栏回显并加载本地测试页 `LOCAL-BROWSER-OK`；`PrintWindow` 截图核对浏览器初始空状态与导航后的页面内容。`docs/images/work.png` 已更新为改版后的工作模式截图。
- **尚未验证**：拖放、触摸/触控笔输入、真实系统窗口贴靠、高对比度主题截图、实时区域的屏幕阅读器端到端播报；这些项仍列在第三节，需要交互式桌面或对应环境。

## 六、2026-12-21 重构与加固记录

以下记录对应本次代码重构与安全加固（第一至第五节保留 2026-12-19 至 2026-12-20 的历史验收结果）：

- **Core 测试**：`tests/Mochi.Core.Tests` 共 72 个测试（含 `HardeningTests.cs` 19 个回归测试），Debug 与 Release 配置均通过 72 / 72。
- **App 构建**：Debug 与 Release 无打包构建均为 0 警告 0 错误。
- **脚本与工作流校验**：`scripts/package.ps1` 与 `scripts/release.ps1` 通过 PowerShell 语法解析；`.github/workflows/ci.yml` 与 `.github/workflows/release.yml` 通过 YAML 解析。
- **未在本次会话复验的项目**：目录重组与 UI 重构（`Theme/Tokens.xaml` 与 `Styles.xaml`、`ChatPane`、首页概览条、`Ctrl+K` 搜索胶囊、工作区右栏拖拽与折叠、两行式记录/待办页头、笔记 Markdown 预览、设置中心分组图标与卡片布局）后的运行时 UIA 回归与视觉截图复验、真实第三方模型/搜索/MCP HTTP/OTel 端到端调用、交互式桌面下的桌宠拖动与拖放、`scripts/package.ps1` 完整打包与 MSIX 签名安装。
