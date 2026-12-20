# Mochi 架构说明

本文说明当前实现的结构与数据流，面向需要继续维护或扩展 Mochi 的开发者。行为与使用说明见 [README](../README.md)，阶段计划与验收范围见 [PLAN.md](PLAN.md) 与 [ACCEPTANCE.md](ACCEPTANCE.md)。

## 工程结构

| 项目 | 目标框架 | 职责 |
| --- | --- | --- |
| `src/Mochi.Core` | `net10.0-windows` | SQLite（`Data/Stores/` 与数据库基础设施）、设置、Provider 适配器、Agent 组合、工具、审批、卡片、会话运行时、会话导出、MCP、搜索、遥测；不引用 WinUI |
| `src/Mochi.App` | `net10.0-windows10.0.26100.0`，x64 | WinUI 3 应用，按职责分为 `Theme/`（`Tokens.xaml`、`Styles.xaml`、`MochiPalette.cs`）、`Shell/`（`MainWindow`、`PetWindow`、`GlobalSearchDialog`）、`Services/`（`AppServices`、`AppHelpers`、`DialogTheme`、`TrayHost`、`AutostartService`）与 `Features/`（`Home/`、`Chat/`、`Daily/`、`Work/`、`Settings/` 及 `Settings/Sections/`） |
| `tests/Mochi.Core.Tests` | `net10.0-windows` | xUnit；用脚本化 `IChatClient` 与临时 SQLite 验证 Core |
| `scripts/package.ps1` | PowerShell 7 | 生成绿色版 zip 与 MSIX；签名与校验文件 |
| `scripts/release.ps1` | PowerShell 7 | 带版本标记包装打包 |
| `.github/workflows` | GitHub Actions | CI 构建/测试与 tag 触发的 Release |

依赖保持在：Windows App SDK 2.7.2、Microsoft Agent Framework 1.29、Microsoft.Extensions.AI 11.1、Microsoft.Data.Sqlite、Markdig、WebView2、Microsoft Agent Framework Anthropic 适配器、Azure.AI.OpenAI、Google.GenAI、OllamaSharp、ModelContextProtocol、OpenTelemetry 与 xUnit。没有 MVVM 框架、DI 容器或额外抽象层。

## 应用启动与生命周期

入口是 `App.xaml.cs` 的 `OnLaunched`：

1. 用命名 Mutex（`Local\Mochi.SingleInstance`）判断是否已有实例；第二个实例设置命名事件后退出，第一个实例通过后台等待线程把主窗口重新显示出来。
2. `AppServices` 实现 `IAsyncDisposable`，初始化数据目录、SQLite（`MochiDb.Initialize`，执行幂等 DDL、`PRAGMA busy_timeout=5000` 与 `user_version = 1`）、存储与服务；默认模板仅在 `SettingKeys.TemplatesSeeded` 为 false 时写入一次；启动时调用 `Sessions.RecoverStreamingMessages()` 把上次异常中断的 Streaming 消息标记为 Interrupted 并将其残留的 pending 卡片标为 expired。
3. 创建主窗口并显示初始页面（`lastPage`：home / daily / work）。
4. 创建 `PetWindow`，如果设置里 `petVisible` 为真则显示；创建 `TrayHost`（隐藏的消息窗口 + `Shell_NotifyIcon` + `RegisterHotKey`）。
5. 主窗口 `AppWindow.Closing` 被拦截：未在退出时取消关闭并隐藏窗口，同时保存位置与大小；桌宠窗口的关闭同样被拦截并改为隐藏。
6. 托盘「退出」调用 `ExitApplication`：释放 MCP 子进程（`McpManager.DisposeAsync` 最多等 2 秒）、释放遥测、移除托盘图标、关闭两个窗口、释放事件/互斥量后退出进程。

`AppServices` 是整个 App 的单例服务容器，包含：`Sessions`、`Approvals`、`Settings`、`Providers`、`Workspaces`、`Data`、`SlashCommands`、`Templates`、`McpServers`、`Mcp`、`Attachments`、`Clipboard`、`PolicyStore`/`ToolPolicies`、`Events`、`Telemetry` 与 `Runner`（`ChatRunner`）。

日常页侧栏会话列表启用 `IsItemClickEnabled` 与 `ItemClick` 处理：停留在记录/笔记/待办标签时点击当前已选会话也会调用 `ShowChatView` 返回对话。日常页的对话/记录/笔记/待办标签保存到 `settings.dailyTab`，再次进入日常页且未指定会话时恢复上次标签；从首页最近会话进入时仍显示对话。`DailyView.SelectSession` 把所选会话写入 `settings.lastDailySession`，`InitializeContent` 在未指定会话或指定会话已不存在时恢复该会话，找不到时回退第一项。日常页与工作页会话标题栏提供置顶/取消置顶按钮（`Pin_Click`，按钮 `PinButton` 名称与 `PinIcon` 字形随状态切换），置顶状态写入 `sessions.Pinned` 并发布 `SessionChangedEvent`，会话列表保持 `Pinned DESC, UpdatedAt DESC` 排序，列表项元信息以「置顶 · 」开头，置顶项列表项设置 `HelpText="已置顶"`；首页最近会话元信息同样以「置顶 · 」开头并设置该帮助文本；提示栏显示「已置顶会话。」或「已取消置顶。」。日常与工作视图用进程内静态 `ComposerDrafts` 按会话 ID 保存 `InputBox` 文本：`InputBox_TextChanged` 写入或移除当前草稿，`LoadChat` 时用 `RestoreComposerDraft` 恢复对应草稿并抑制斜杠/引用菜单；切页或切换会话后草稿仍在，发送清空输入框时同步清除。待发送引用与附件列表同样按会话保存在静态 `ReferenceDrafts`/`AttachmentDrafts` 中，`RebuildComposerChips` 前用 `SyncPendingDrafts` 同步，`LoadChat` 用 `RestorePendingDrafts` 恢复，发送清空或移除标签后同步移除；发送消息后草稿同步清除，切换回原会话不会恢复已发送文本或引用。日常页与工作页通过 `SetTitle` 设置 `TitleText.Text`、`ToolTipService.ToolTip` 与 `AutomationProperties.HelpText`，长会话标题被截断时仍可悬停或由辅助技术读取完整标题；`FilePanel.RootText` 通过 `SetRootText` 同样设置完整路径的 ToolTip 与 HelpText，日常/工作实际会话列表项、首页最近会话项与笔记列表项设置完整标题 ToolTip，输入区引用/附件标签设置完整标签文本 ToolTip；设置页的模型、MCP、模板、斜杠命令与白名单/技能目录列表项也以完整显示标签作为 ToolTip。删除当前会话后，日常页与工作页的 `EnsureValidSelection` 先清空会话搜索框再刷新列表，选择首个可用会话（工作页仅在工作区确实没有会话时才新建）；`WorkView.ActivateWorkspace` 切换工作区前清空会话搜索框再刷新列表并按需选择或新建会话，避免搜索词过滤掉目标工作区已有会话而误建「新对话」。`WorkView.SelectSession` 把所选会话写入 `settings.lastWorkSession`，初始化且未指定会话时若该会话在当前会话列表（工作区与日常会话开关过滤后）中则选中，否则回退 `FirstSessionId()`。工作页的文件/浏览器面板选择保存到 `settings.workPanel`，再次进入且未指定会话时恢复浏览器面板；「日常会话」开关保存到 `settings.workDailySessions`，未指定会话时恢复，新建工作会话或切换工作区时写回 `false`。设置页分区保存到 `settings.settingsSection`（默认 `models`），重新打开设置页时恢复对应分区。主窗口通过 `ShowHome`、`ShowDaily`、`ShowWork`、`ShowSettings` 切换并缓存一级页面实例（避免切换时反复销毁重建 `WebView2`），退出时调用 `DisposeCachedViews()` 释放资源；顶部 AppBar 提供胶囊搜索按钮与 `Ctrl+K`（`Shell/GlobalSearchDialog`），跨会话、笔记、待办与碎片检索并跳转，模式切换滑块带 `DoubleAnimation` 平滑平移动画。主题资源拆分为 `Theme/Tokens.xaml`（浅/深画刷、语义状态色与平滑径向光晕 `ChatGlowBrush`）、`Theme/Styles.xaml`（分段槽、搜索胶囊、轻量图标按钮、列表选中指示条等通用样式）和 `Theme/MochiPalette.cs`，由 `App.xaml` 依次合并。`Features/Chat/ChatPane` 承担 `DailyView` 与 `WorkView` 共用的对话、输入、欢迎快捷提示、斜杠/`@` 菜单、附件、流式滚动和会话操作，草稿、引用、附件与会话列表项辅助逻辑集中在 `Features/Chat/ChatHelpers`（含统一 `ChatDrafts`）；`Features/Daily` 中的 `RecordsView`/`TodosView` 采用两行式页头与状态/来源/标签胶囊，`NotesView` 采用卡片列表与纸面编辑区并支持 Markdown 编辑/预览切换；`Features/Work/WorkView` 右侧面板支持折叠/展开与 `Thumb` 拖拽调宽（280–560px，双击复位 340px）；`Features/Settings/SettingsView` 左侧导航带 Fluent 图标并按语义留白分组，`Sections/` 下 9 个分区统一卡片化表单布局。`MessageView` 将消息操作按钮置于用户气泡左侧齐底与助手头像栏下方，工具调用展开后按「参数」「结果/错误」分块展示并带状态圆点，审批与交互卡片显示图标与状态胶囊。内容对话框经 `AppHelpers.SafeShowDialogAsync` 与 `DialogTheme.Apply` 统一套用品牌默认按钮与焦点资源（目前直接 `new ContentDialog` 6 处，均汇入该入口）。`TrayHost` 处理 `TaskbarCreated` 重建图标并异步分派点击/菜单/热键；`AutostartService` 在 MSIX 包身份下禁用注册表自启写入，非打包运行下会检测指向旧路径的残留启动项。宽屏时页面内容限制最大宽度并居中（首页内容列 940、日常各数据页所在聊天列 1120、工作对话列 1280、设置内容网格 1320），常规窗口与 1220×680 最小窗口下这些上限不生效。

主窗口使用 48 逻辑像素高的自绘 AppBar 作为标题栏：左侧是图标与「Mochi」品牌区，中间是首页按钮、日常/工作双状态开关（滑块覆盖当前模式文字），右侧是设置按钮；模式开关的滑块位置与文字由 `MainWindow.UpdateNav` 更新。`ExtendsContentIntoTitleBar` 与 `TitleBarHeightOption.Tall` 让系统最小化/最大化/关闭按钮为 48×48，与 AppBar 等高对齐。AppBar 在非交互区域按下时捕获指针并记录光标与窗口位置，移动超过 4px 后通过 `AppWindow.Move` 拖动窗口，双击空白区域切换最大化/还原，并排除右侧 146 逻辑像素的系统按钮区域与内部控件，使三个系统按钮继续由原生命中处理；`SetTitleBar(TitleBarBrand)` 同时保留品牌区的原生标题栏行为。颜色、圆角与控件高度集中在 `App.xaml`：基础高度 34（输入、列表、正文按钮）、38（AppBar 图标与模式开关），圆角 8（分段标签）/10（按钮、输入、列表项）/12（开关与部分消息卡片）/14（卡片、消息卡片、工具展开条）/16-18（大容器）；未显式指定样式的 Button 统一为 34 高、10 圆角、12×7 内边距。`SessionListItemStyle` 使用自定义 `ListViewItem` 模板绘制圆角选中与悬停背景，并复用于会话、首页最近会话、笔记和设置分区等列表。`Assets/Mochi.ico` 通过 `ApplicationIcon` 写入 exe，并由 `AppWindow.SetIcon` 用于主窗口和桌宠；`TrayHost` 用 `LoadImageW` 加载同一 ico。MSIX 磁贴、锁屏与启动图由同一套「麻」字渐变图标的 PNG 资源提供。复选框、单选按钮选中态与 InfoBar 信息级图标在深、浅主题资源中都覆盖为品牌粉与对比色图标；自定义按钮和 Toggle 样式的键盘焦点描边使用品牌强调色与不透明窗口底色，文本框聚焦边线（`TextControlBorderBrushFocused`）、文本框/密码框/文本块的选区高亮（`TextSelectionHighlightBrush`，深浅主题均为 #9B3E5E）以及 ComboBox 聚焦边框（`ComboBoxBackgroundBorderBrushFocused`）与聚焦提示条（`ComboBoxItemPillFillBrush`）也使用品牌强调色，ComboBox 与 RadioButton 的焦点描边跟随同一品牌色；Markdown 行内链接与自动链接的前景使用 `MochiPalette.Accent`（深 #F2A9BB、浅 #C25D7B），与行内代码一致；`MenuFlyoutPresenter` 统一使用 `DialogSurfaceBrush` 背景、1px `CardStrokeBrush` 边框与 12px 圆角，`MenuFlyoutItem`/`ToggleMenuFlyoutItem` 与 `ComboBoxItem` 的焦点描边使用品牌强调色；ComboBox 下拉面板通过 `ComboBoxDropDownBackground`/`ComboBoxDropDownBorderBrush` 使用同一表面色，选中项保留微妙叠加并显示品牌粉提示条；下拉列表的选中背景通过 `ComboBoxItemBackgroundSelected*` 改为品牌柔粉叠加；`ToolTip` 通过隐式样式使用 `DialogSurfaceBrush` 背景、1px `CardStrokeBrush` 边框、8px 圆角与 10×6 内边距；工作页文件树通过 `TreeViewItemBackgroundSelected*` 与 `TreeViewItemSelectionIndicatorForeground*` 将选中背景和指示条改为品牌色；TreeViewItem / ListViewItem 的焦点框通过 `ListViewItemFocusVisualPrimaryBrush`（浅 #C54A6E、深 #F2A9BB）与 `ListViewItemFocusVisualSecondaryBrush`（浅 #FBF7F3、深 #1B1E26）覆盖，避免浅色主题回退到深色系统描边。所有明暗主题画刷定义在 `XamlControlsResources` 之后合并的 ResourceDictionary 的 `Light`/`Default` 主题字典中（`BrandMarkBrush` 留在根资源），使应用画刷与 WinUI 内置控件的主题覆盖都按当前主题解析；`AppWindow.TitleBar` 的系统按钮前景色随 `Shell.ActualTheme` 在白色与 #1B1E26 间切换，并在 `ActualThemeChanged` 与 `Loaded` 时刷新。PasswordBox 通过隐式样式与 TextBox 同为 10px 圆角、34 最小高度，选区高亮使用 `TextSelectionHighlightBrush`，聚焦沿用 `TextControlBorderBrushFocused`。聊天输入框在本地资源中把聚焦边框设为透明，保留外层圆角容器。笔记页左列、记录页与待办页在无内容与搜索无结果时显示对应提示文字；日常与工作侧栏的会话搜索无结果时在列表顶部显示「没有找到匹配的会话。」，无会话时显示「还没有会话。」。`Shell` 中的 0×0 `InitialFocusSink` 在窗口加载时接收焦点，避免启动时首个可聚焦控件（首页导航）显示焦点框；后续 Tab 键盘导航仍可进入 AppBar 控件。主窗口默认尺寸为 1240×800，`OverlappedPresenter.PreferredMinimumWidth/Height` 设定最小 1220×680；恢复保存的位置与尺寸时仅采用不小于该下限的值，并对位置做工作区夹取。`MainWindow` 通过 `AppWindow.Changed` 在普通态记录窗口边界，并以 `PersistWindowPlacement` 在关闭或托盘退出时保存最近普通边界与 `mainMaximized`；最大化关闭不会写入最大化后的屏幕边界，重启时先按普通边界恢复再重新最大化。内容对话框使用隐式 `ContentDialog` 样式与 `Services/DialogTheme`：背景取 `DialogSurfaceBrush`（深 #242730、浅 #FFFFFF）、1px 边框、16px 圆角；全部 22 处 `ContentDialog` 创建后调用 `DialogTheme.Apply`，打开后把 `DefaultButton` 对应按钮设为 `BrandAccentButtonStyle`、其余按钮设为 `MochiSecondaryButtonStyle`（34 高、10 圆角），并把 `TextControlBorderBrushFocused`、`ComboBoxBackgroundBorderBrushFocused` 复制到对话框资源中，避免弹层内默认按钮与文本框焦点回退到 WinUI 模板硬编码的系统蓝。

聊天区滚动策略：`DailyView` 与 `WorkView` 的 `MessagesScroll` 以距底 24px 作为贴底阈值；`ViewChanged` 通过 `VerticalOffset` 是否减小区分用户上滚与内容增长或重新加载。贴底时随流式内容持续滚到最新；用户上滚后停止自动滚动并显示 36×36 的 `ScrollToBottomButton`（`ScrollToBottomButtonStyle`：`DialogSurfaceBrush` 背景、`CardStrokeBrush` 1px 边框、18 圆角，品牌柔粉悬停/按下与品牌焦点框）；点击浮钮或发送新消息恢复并滚到底部，切换会话与空状态会重置贴底状态。进入日常/工作视图或点击「新对话」后调用 `InputBox.Focus(FocusState.Programmatic)` 聚焦输入框，切换已有会话时焦点保留在列表。点击停止生成后设置 `_focusComposerOnIdle`，待回合结束（`_busy` 变回 false）的 `UpdateUi` 中重新聚焦输入框；切换会话会清除该标记。两页侧栏的「新对话」按钮带 `Ctrl+N` 键盘加速键与「新对话（Ctrl+N）」提示，触发后同样聚焦输入框；若会话搜索框有内容会先清空，避免新建会话被当前过滤条件隐藏。生成期间两页都会禁用「新对话」按钮，日常页还在 `NewSession_Click` 中检查 `_busy`，避免旧回合在后台继续运行。桌宠展开对话点击停止后也设置 `_focusComposerOnIdle`，在 `UpdateUi` 检测到 `_busy=false` 且展开时聚焦输入框；收起桌宠或新建对话会清除该标记。

笔记页编辑区用标题、标签、正文三个 `TextBox` 的 `TextChanged` 跟踪未保存改动（加载与清空时抑制）。切换笔记、点击「新建笔记」、编辑中搜索或刷新列表、离开笔记页以及外部笔记数据变化时，若有草稿改动会先调用 `AutoSaveDraft` 写入 SQLite；空草稿不新建，标题留空保存为「未命名笔记」，自身写入通过 `_ignoreSelfChange` 抑制重复刷新；「保存」按钮带 `Ctrl+S` 键盘加速键与「保存（Ctrl+S）」提示。主窗口关闭（收进托盘或退出）时 `App.OnMainWindowClosing` 先持久化窗口位置再触发静态事件 `MainWindowClosing`；`NotesView` 在加载时订阅、卸载时退订，收到事件先调用 `AutoSaveDraft` 保存尚未落盘的草稿，成功后用 `Reload(_editingId)` 同步列表标题与内容。未保存草稿（`_editingId` 为空且编辑器有内容）点「删除」时弹出「舍弃草稿」确认框，确认后清空编辑器并提示「已舍弃草稿。」，空草稿仍提示「先选择一篇已保存的笔记。」；删除已有笔记确认框显示当前标题（空标题显示「未命名笔记」）；记录删除确认框显示去换行并截断到 24 字的摘录。记录的新增、编辑、删除成功后状态栏分别显示「已记下。」「已保存。」「已删除。」；待办分别显示「已新建。」「已保存。」「已删除。」，勾选或取消勾选后显示「已完成待办。」或「已恢复为未完成。」。待办页工具栏提供「全部」「未完成」「已完成」「已逾期」四个筛选按钮，与搜索词叠加过滤卡片（「已逾期」只列出 `Status=open` 且 `DueDate` 早于当前时间的待办），筛选下没有待办时显示对应空状态。非「已完成」列表中的未完成待办按到期日升序排列（无到期日排后），同到期日按创建时间倒序；「全部」中已完成项按完成时间倒序排在未完成项之后，「已完成」按完成时间倒序；已完成卡片元信息以「完成于 MM-dd HH:mm」显示完成时间。待办对话框包含标题、到期日（`yyyy-MM-dd`）及「今天」「明天」「清除」快捷按钮（名称「到期日设为今天」「到期日设为明天」「清除到期日」）、备注、标签，到期日按本地日末 23:59:59 存为 Unix 毫秒；卡片元信息显示「截止 yyyy-MM-dd」，未完成且已过期时追加「（已逾期）」；到期日非空且格式不符时在输入下方显示错误提示并禁用「保存」，改正后恢复，提交时仍保留格式校验。笔记搜索无匹配（列表为空）时，如果当前编辑的笔记仍存在，保留编辑器与 `_editingId` 而不调用 `BeginNew`；清空搜索后会重新选中这篇笔记。笔记「新建笔记」、记录「记一条」、从剪贴板新增记录与待办「新建待办」会先清空各自搜索框；笔记页通过 `_skipNextSearchReload` 忽略程序化清空触发的延迟 `TextChanged`，清空后先 `Reload(null)` 再 `BeginNew`，避免新编辑器被加载的旧笔记覆盖。笔记列表与其列表项按标题设置 `AutomationProperties.Name`，标题、标签、正文输入框分别命名为「笔记标题」「笔记标签」「笔记正文」；待办卡片复选框按条目命名为「待办：<标题>」，便于屏幕阅读器与 UIA 识别。记录页工具栏提供「全部」「今天」「近 7 天」日期范围筛选按钮，与搜索词叠加并按本地日期过滤，范围内没有记录时显示对应空状态；记录范围写入 `settings.recordsRange`、待办筛选写入 `settings.todosFilter`，视图加载时恢复（未知值回退全部）。记录页「＋ 记一条」与待办页「＋ 新建待办」打开对话框时不清空搜索框，取消后保留搜索词；新建保存成功后才清空搜索框使新条目可见，编辑已有条目不改变搜索；待办页在「已完成」或「已逾期」筛选下保存新待办后会回到「全部」并写回 `settings.todosFilter`，使新待办立即可见。记录卡片另提供「复制」按钮，命名为「复制记录：<摘录>」，点击调用 `ClipboardService.WriteText(fragment.Text)` 并提示「已复制记录。」，失败提示「复制失败：<原因>」。记录与待办卡片的操作按钮按条目命名为「编辑记录：<摘录>」「删除记录：<摘录>」（换行转空格、超过 18 字加省略号）与「编辑待办：<标题>」「删除待办：<标题>」。模型、子代理模板与 MCP 服务列表在无条目时显示空状态提示（列表刷新时按条目数切换）。设置页的模型、斜杠命令、子代理模板、MCP、文件/技能与遥测、联网搜索、工具权限与桌宠启动表单也通过 `AutomationProperties.Name` 命名输入框、下拉框与动态列表项（如「模型配置列表」「命令名称」「MCP 服务名称」、目录值与「<工具名> 权限」）。主界面核心控件同样命名：输入框「输入消息」/「输入任务或问题」、会话列表、模型选择、工作区选择、消息列表、最近会话，以及文件面板的「文件树」「文件预览」「图片预览」。输入区引用与附件标签的「×」按钮按标签文本命名为「移除引用：<标题>」/「移除附件：<文件名>」，并带「移除」提示。工作页浏览器面板的后退/前进按钮、地址框与 `WebView2` 分别命名为「后退」「前进」「地址栏」「浏览器内容」；WebView2 未就绪时点击「刷新」或「前往」会在状态栏提示「浏览器正在初始化，请稍候。」，初始化失败后 `_initError` 保留原因并提示「浏览器不可用：<原因>」；状态栏位于工具栏与 WebView2 之间，地址为空点击「前往」时提示「请输入网址。」，提示打开后可从 UIA 主窗口树读取。17 个 `InfoBar` 与笔记空状态 `EmptyText` 设置 `AutomationProperties.LiveSetting="Polite"`；记录/待办 `EmptyText`、日常/工作 `SessionEmptyText`、首页 `EmptyRecents`、文件面板 `FilterNote` 与模型/MCP/模板设置 `EmptyText` 同样设为礼貌实时区域，`MessageView.BuildCard` 的卡片校验/提交错误文本与 `TodosView` 的到期日内联错误文本在代码中设置 `AutomationProperties.SetLiveSetting(..., AutomationLiveSetting.Polite)`（界面合计 27 处 XAML 与 2 处代码 `LiveSetting`，共 29 处），状态、错误、空结果与筛选上限提示变化可作为实时区域内容。

## 存储

`MochiDb` 使用 SQLite WAL 与幂等建表，数据库位于 `<数据目录>\mochi.db`。主要表：

- `sessions`（Id、Title、Origin、WorkspaceId、时间戳、LastModelProfileId、Pinned、CurrentSnapshotJson）
- `messages`（Id、SessionId、Seq、Role、BlocksJson、Status、ModelProfileId、MetaJson）
- `turns`（Id、SessionId、UserMessageSeq、CompletedAt、SnapshotJson）
- `approvals`（审批日志；RequestId、ToolName、ArgsJson、RequestJson、Decision/Scope、Mode 等）
- `fragments`、`notes`、`todos`
- `agent_templates`、`slash_commands`、`provider_profiles`、`tool_policies`、`mcp_servers`、`settings`、`workspaces`、`subagent_tasks`（建表但当前未作为界面数据源）

`settings` 是键值表，保存默认模型、工作区选择、默认工作目录、白名单、搜索配置（DPAPI 加密的 Key）、技能目录、桌宠状态与位置、快捷键、发送键、窗口位置、主窗口上次页面等。`ProviderStore` 与 `McpServerStore` 对 API Key、MCP 请求头/环境变量使用 `SecretProtector`（DPAPI CurrentUser）。

附件文件位于 `<数据目录>\attachments\<会话 ID>\<附件 ID><扩展名>`；技能位于 `<数据目录>\skills\<技能名>\SKILL.md`。Fork 时会把被复制消息引用到的附件文件复制到新会话目录。

## Agent 构建与会话运行

`ChatRunner` 负责一轮会话的完整生命周期：

1. 获取会话级 `SemaphoreSlim`；如果已有回合在运行则抛出「该会话正在运行」。同一锁也被审批、撤销、分叉、重新生成等入口使用，保证主窗口与桌宠不会同时推进同一会话。
2. 若会话有待审批操作则拒绝开启新回合。
3. 解析模型配置（会话上次模型或指定模型 → 默认模型）：`ResolveProfile` 发现配置不存在时回退到默认模型，并在回合开始时写回会话 `LastModelProfileId`；审批恢复、重新生成/分叉与 Harness 状态查询共用该解析。插入用户消息与 Streaming 状态的助手消息，自动标题（仅标题为「新对话」时）。
4. `BuildAgentAsync` 组装 `AgentBuildContext`：工作区根/默认工作根、`PathPolicy`、`TodoProvider`/`AgentModeProvider`、MCP 工具与自动允许列表、后台子代理模板、技能目录、自建搜索服务、`RequestCard` 委托与 `PathPolicy` 白名单。
5. `AgentFactory.Create` 调用 `ProviderFactory.CreateChatClient` 得到 `IChatClient`，再由 `AsHarnessAgent` 组合 `HarnessAgentOptions`：工具（带审批包装）、自定义上下文提供者、Skills、HostedWebSearch、OTel、序列化、最大迭代次数等。
6. 加载或反序列化 `AgentSession` 快照，再调用 `RunStreamingAsync` 消费 `AgentResponseUpdate`。

`AgentFactory` 的关键配置：

- 工作模式启用自定义 `TodoProvider` 与 `AgentModeProvider`，并关闭框架默认的同类提供者，避免重复；通过 `AIContextProviders` 注入，同时可加入 `BackgroundAgentsProvider`（按子代理模板）。
- 工作模式且存在技能目录时启用 `AgentFileSkillsSource`；否则关闭 Agent Skills Provider。
- 仅工作模式且模型配置开启 `HostedSearch` 时启用 HostedWebSearch；仅工作模式启用 OTel。
- 工具审批通过 `ToolApprovalAgentOptions.AutoApprovalRules` 与 `ShouldAutoApprove` 判断：策略为 Allow，且路径敏感工具的所有路径都在允许根内；否则工具被 `ApprovalRequiredAIFunction` 包装，由框架产生 `ToolApprovalRequestContent`。
- 工具权限页提供按工具名称或说明筛选的 `搜索工具` 输入框，无匹配时显示提示文本，修改策略仍写入 `PolicyStore` 并在状态栏反馈；存在覆盖时工具栏「全部恢复默认」按钮可用，经确认后逐项清除覆盖并重建列表；工具默认策略在 `ToolCatalog`；`ToolFactory.Build` 按模式过滤、按 Deny 跳过、按 Ask 包装；MCP 工具在 `ToolFactory` 里按策略或服务器自动允许列表包装；第 5 阶段加入的 `show_card` 属于只读自动工具。本地待办工具支持可选到期日（`yyyy-MM-dd`）：`todos_create` 可传 `dueDate`，`todos_update` 传 `-` 可清除，`todos_list` 输出「到期=yyyy-MM-dd」并在未完成且已过期时追加「（已逾期）」。

`ChatRunner.ProcessUpdate` 把更新归并成 `MessageBlock`：文本增量（节流发布）、`tool_call`、`tool_result`、`approval_request`、`error`；每次变化写入数据库并通过 `SessionEventBus` 发布 `MessageUpsertedEvent`。回合结束（无待审批）时序列化 `AgentSession`，更新 `messages`、`turns`、`sessions.CurrentSnapshotJson`，并发布会话/工具状态事件。

### 审批暂停与恢复

当模型请求需要审批的工具时，Harness 返回 `ToolApprovalRequestContent` 而不是执行工具；`ChatRunner` 将助手消息置为 `WaitingApproval`，写入 `approvals`（含序列化请求），保存当前 AgentSession 快照并结束本次 `RunStreamingAsync`。

用户决定时 `ResolveApprovalAsync` 在会话锁内：读取暂存请求，应用「始终允许/拒绝」到工具策略（读文件类允许还会计算并加入白名单目录），创建模型能理解的 `CreateResponse`/`CreateAlwaysApproveToolResponse`，重建 agent 并恢复快照，然后以一条包含审批响应的用户消息调用 `DriveAsync`；模型据此继续或放弃工具调用。撤销/分叉/重新生成会拒绝在有 pending 审批时执行。

### 卡片（show_card）

`show_card` 是普通工具：模型调用时进入 `MochiToolSet.ShowCard`，经 `CardSpecCodec.Normalize` 规范化为 `CardSpec` JSON（问题最多 10 个、每个选项有 label/description、单选/多选至少两个选项、确认题默认「确认/取消」），再等待 `ChatRunner.RequestCardAsync`。

`RequestCardAsync` 在当前助手消息里追加一个 `card` 块（Decision=pending），先登记 `PendingCard` 再持久化并发布事件；工具在 `TaskCompletionSource` 上等待。界面上的卡片按钮调用 `ChatRunner.AnswerCardAsync(sessionId, requestId, answerJson)`：它更新卡片块（Decision=answered，Result 为答案 JSON），持久化并发布，然后完成 TCS，工具返回答案 JSON，模型在同一回合继续。

取消回合时 `CancelTurnAsync` 会取消该会话所有 `PendingCard`，`RollBackTurn` 把未作答的卡片标记为 expired，并恢复最近完成快照。应用重启时 `RecoverStreamingMessages` 把 Streaming 消息改为 Interrupted；界面仅在助手消息仍为 Streaming 时允许作答，因此重启后残留的 pending 卡片显示为已过期。

### 快照、撤销、重新生成与分叉

- `turns` 以 `UserMessageSeq` 为键保存每轮完成的 AgentSession 快照；`sessions.CurrentSnapshotJson` 是下次构建 agent 时恢复的当前快照。
- `UndoToBeforeUserMessageAsync`：在会话锁内删除该用户消息及之后的消息与 turns，恢复最近完成快照，发布 `SessionResetEvent`，返回该用户文本。
- `RegenerateFromUserMessageAsync`：在锁内校验模型配置，取出该用户消息的文本、引用块与附件（从附件目录还原 `AttachmentInput`），删除该消息及之后的消息/turns，恢复快照并发布 Reset 事件，然后按传入的模式与模型重新调用 `RunTurnAsync`。
- `ForkFromMessageAsync`：从用户消息分叉时复制它之前的消息，从已完成助手消息分叉时复制到该助手消息为止；复制对应的 turns 与附件文件，新会话沿用原 Origin、WorkspaceId、LastModelProfileId，并把快照设为最后一个被复制 turn 的快照。
- 所有入口都拒绝会话正在运行或存在 pending 审批时执行；成功后通过 `SessionResetEvent` / `SessionChangedEvent` 让所有视图重新加载。

### 会话级同步

`SessionEventBus` 发布 `SessionChangedEvent`、`MessageUpsertedEvent`、`SessionDeletedEvent`、`SessionResetEvent`、`HarnessStateChangedEvent`。`HomeView` 加载时订阅事件总线，收到 `SessionChangedEvent`、`SessionDeletedEvent` 或 `SessionResetEvent` 后在 UI 线程刷新最近会话，卸载时退订。主窗口的 Daily/Work 视图与 PetWindow 都订阅事件，并在自己的 UI 线程 `DispatcherQueue.TryEnqueue` 处理；因此同一会话在桌宠和主窗口同时打开时，流式文本、审批、卡片和完成状态会同时更新。写入由会话锁串行化，一端在运行时另一端的发送按钮会被禁用。

## 系统集成（App）

### 桌宠窗口

`PetWindow` 是无边框、置顶、不进任务栏/Alt-Tab 的 WinUI 窗口：

- 构造时设置 `OverlappedPresenter.SetBorderAndTitleBar(false, false)`、不可调整大小/最大化/最小化，`AppWindow.IsShownInSwitchers = false`；清除窗口样式中的 WS_CAPTION 与 WS_THICKFRAME 并设置 WS_EX_TOOLWINDOW，同时通过 DWM 去掉边框绘制，避免圆角区域外出现系统白边。
- 折叠态窗口尺寸 80 逻辑像素，`SetWindowRgn` 用椭圆区域；展开态 300×420 逻辑像素，用半径 14 的圆角矩形区域；按 `GetDpiForWindow` 缩放。
- 折叠面是一个自定义样式的 Button（`AutomationProperties.Name = 麻薯桌宠`），有单击展开、双击打开日常主界面、拖动移动、右键菜单和拖放事件。单击/双击通过 Click 时间戳区分；拖动通过 `UIElement.PointerPressed/Moved/Released` 的 handledEventsToo 处理，读取 `GetCursorPos` 计算窗口位移，拖动结束后把 `petX/petY` 写入设置。
- 位置在展开时按显示器工作区调整，收起时回到保存的折叠位置；位置记忆在 `petX/petY`，置顶状态在 `petTopmost`，显隐状态在 `petVisible`。
- 折叠桌宠的右键菜单提供打开日常主界面、打开工作模式、新建对话、置顶/取消置顶、设置、隐藏桌宠与退出，并按桌宠中心位于工作区上半区或下半区选择向下或向上展开（`BottomEdgeAlignedLeft` / `TopEdgeAlignedLeft`）。
- 折叠态与展开头部使用与应用图标一致的粉色渐变「麻」字标识，不使用自绘角色图形；展开头部显示该标识（左上角按钮同时用于收起）、标题、`StatusText`（待机中 / 思考中 / 等你处理 / 完成 / 出错了）与三个 34px 按钮：新对话、打开主界面、收起。左上角标识按钮与「收起桌宠」按钮都绑定 `Collapse_Click`，按 Esc 也可收起；`PetWindow.ApplyRegion` 在缩放/状态变化时同步窗口区域，`RemoveWindowBorder` 消除 DWM 白边。窗口根与展开背景使用不透明的 `PetBackgroundBrush`，避免透明内容透出窗口底色。
- 展开对话复用 `MessageView`（`hideTools: true`），使用紧凑卡片与审批条；每条消息视图的文字与操作控件都是原生 XAML。
- `PetWindow` 直接读写 `SessionStore`/`SettingsService`/`ChatRunner`，并通过 `SessionEventBus` 与主窗口同步。折叠态的右键菜单、打开日常/工作/设置/退出等通过构造时传入的回调转到 `App`。

### 托盘、热键与单实例

`TrayHost`（`Services/TrayHost.cs`）创建一个隐藏的顶层 Win32 窗口（注册自定义 `WNDCLASSEXW`），用于：

- `Shell_NotifyIconW` 添加托盘图标（从 `Assets/Mochi.ico` 加载，加载失败时回退系统默认图标），响应左键切换桌宠对话框、右键通过 `TrackPopupMenuEx` 弹出原生菜单（显示/隐藏桌宠、打开日常、打开工作、设置、退出）。
- `RegisterHotKey` 注册全局快捷键（默认 Ctrl+Alt+M，带 MOD_NOREPEAT）；`UpdateHotkey` 在设置页应用新组合，失败时恢复旧组合并通过 `App.IsHotkeyRegistered` 显示状态。
- `WM_HOTKEY` 和托盘回调都在 UI 线程上触发；`App` 的回调负责显示/隐藏桌宠、切换展开状态、打开主窗口页面或退出。
- `App` 用命名 Mutex + EventWaitHandle 实现单实例；第二实例只设置事件并退出，第一实例显示主窗口。

### 设置页

`SettingsView` 是外壳 + 左侧导航 + 右侧内容区，右侧内容卡片使用 `Padding="24,20,24,20"`（9 个设置分区共用），并用 `_sectionViews` 缓存已创建的分区控件；各分区统一为 18px 标题 + 12px 说明的页头、紧接页头的 `InfoBar`、`MaxWidth=720` 的内容区，列表+表单分区使用 300px 左栏（12px 灰色列表标题）+ 20px 间距 + 16px 表单标题，表单内容宽 720px。切换分区不重建视图；模型、MCP、模板、斜杠命令与通用设置通过 `_initialized` 只执行一次加载，保留未保存表单，工具权限每次回到仍重建列表。各分区是独立的 UserControl：`ModelsSettingsView`、`SearchSettingsView`、`McpSettingsView`、`TemplatesSettingsView`、`SlashSettingsView`、`GeneralSettingsView`、`ToolPoliciesSettingsView`、`PetStartupSettingsView`、`DataSettingsView`。设置写入 `SettingsService`（SQLite `settings` 表）或对应的 Store；`DataSettingsView` 在 `Loaded` 时重新统计会话、消息、笔记、待办、碎片、模板与 MCP 服务数量，切换分区后再返回显示最新计数。模型/MCP 列表与通用设置白名单目录、额外技能目录列表为空时显示对应 `EmptyText`，刷新列表后按条数切换可见性（模板默认启动补齐 3 个，删除至空时显示「还没有子代理模板。点「新建」添加。」，已用 UIA 实测）。

- 模型区支持预设、五种 ProviderKind、HostedSearch 开关、测试连接（构造临时 `IChatClient` 调用 `GetResponseAsync`，25 秒超时）。
- 工具权限区直接遍历 `ToolCatalog.All` 并读取 `ToolPolicyStore` 的覆盖项；新 MCP 工具首次「始终允许」后也会出现在那里。
- 数据区用 `VACUUM INTO` 备份 SQLite 数据库。
- 桌宠、快捷键与启动区通过 `App` 的公开方法即时应用桌宠显隐、置顶与热键；开机自启写入当前用户 Run 项。

### 消息渲染与卡片

`MessageView` 是一个 ContentControl，依据 `MessageRecord` 构造 XAML：用户气泡、助手 Markdown（`MarkdownView`，Markdig）、工具轨迹 Expander（可按视图折叠/隐藏）、审批卡片、交互卡片、错误与附件标签。它在 `Update` 中比较块签名，只有结构变化才重建；流式文本通过直接更新 TextBlock 或整体重建渲染。`MessageViewActions` 允许 Daily/Work 视图注入用户消息与已完成助手消息的撤销/重新生成/分叉操作；操作菜单还为这两类消息提供「复制消息」/「复制回复」，按顺序拼接纯文本块后写入系统剪贴板，没有文本块的助手消息不显示复制项。消息操作按钮（省略号图标）命名为「消息操作 <序号>」，并提供「消息操作」的悬停提示与 UIA HelpText。

`BuildCard` 将 `CardSpec` 渲染为 RadioButton/CheckBox 与「提交」按钮；提交时校验必答题，缺少必答项时显示「请回答所有必答问题。」并在补齐全部必答项后自动隐藏该提示；答案 JSON 调用 `OnCardAnswer`，成功后不立即改本地 UI，而是等待 `AnswerCardAsync` 触发的数据更新重建为已回答状态；`OnCardAnswer` 的异常向上抛回 `MessageView`，卡片 catch 显示「提交失败：<原因>」并恢复「提交」与选项可用，用户可修正后重试；`DailyView`/`WorkView`/`PetWindow` 的 `HandleCardAnswerAsync` 直接 await `AnswerCardAsync`，不再吞掉异常。`hideTools` 同时用于桌宠的紧凑样式与隐藏工具轨迹。

### Markdown、文件与浏览器面板

`MarkdownView` 用 Markdig 解析后映射为 XAML 元素（标题、段落、列表、任务列表、引用、代码块、表格、链接）；不渲染公式、Mermaid 与内嵌 HTML。代码块「复制」按钮写入剪贴板后显示「已复制」，2 秒后复位为「复制」，写入异常显示「复制失败」并同样复位；按钮带「复制代码」悬停提示与含语言、首行摘录的 `HelpText`（如「复制 csharp 代码：Console.WriteLine("hi");」）。工作视图右侧栏的「文件 / 浏览器」标签使用等宽分段切换按钮，内容卡片 `CornerRadius=16`、`Padding=12`。`FilePanel` 在目录树上方提供根目录名（`DisplayRoot` 显示末级目录名，完整路径保留在 `RootText` 的 ToolTip 与 HelpText）、刷新与资源管理器图标按钮和 `筛选文件` 输入框：输入时递归枚举工作区（最多扫描 40000 项、返回 300 项匹配，忽略不可访问项），以相对路径列出匹配文件，无匹配显示「（无匹配文件）」，清空恢复目录树；匹配达到 300 项时在筛选框下方显示「仅显示前 300 项匹配。」，扫描到 40000 项时追加「扫描到 40000 项后停止，结果可能不完整」，普通筛选或无匹配时隐藏该提示；切换工作区时 `SetWorkspace` 清空 `FilterBox` 避免旧筛选隐藏新工作区文件；未选择工作区、目录不存在或空目录时在树区域显示 `EmptyState`（「选择一个工作区后查看文件」「工作区目录不存在」「这个工作区还没有文件。」）；并提供文本/图片预览。`BrowserPanel` 嵌入 WebView2，工具栏使用后退/前进/刷新图标按钮、圆角地址栏与柔和强调「前往」按钮；未加载页面时显示「输入网址开始浏览」空状态 `BrowserEmpty`，`NavigationStarting` 或成功设置 `Web.Source` 后隐藏。

## 工具与扩展

- 工具按会话构建：`MochiToolSet`（应用数据工具）、`FileToolSet`、`ShellToolSet`、`WebToolSet`、`GitToolSet`（仅工作）、`WebSearchToolSet`（仅工作且已配置搜索）、`show_card` 与 `get_current_time`。
- 审批粒度与路径策略：`ToolPolicyService.GetEffective` 读取默认策略 + 用户覆盖；`PathPolicy` 负责根内/根外判断，`ExtractPaths` 给路径敏感工具做参数解析；读文件审批选择「始终允许」会计算白名单目录。
- Shell：`ProcessRunner` 启动 PowerShell，安装超时与取消回调，终止进程树，输出截断。
- MCP：`McpManager` 为每个启用的服务器创建 `StdioClientTransport` 或 `HttpClientTransport` 的 `McpClient`，列出工具并按 `mcp__<server>__<tool>` 重命名；启动时异步刷新，设置页保存/导入/刷新时 `AppServices.RefreshMcpAsync`，退出时等待释放。自动允许工具由 `AutoAllowTools` 决定，其余默认询问并在首次「始终允许」后写入工具策略。
- Skills 与后台子代理：由 `AgentFactory` 根据工作模式和目录/模板状态启用；模板保存于 `agent_templates`。
- Provider：`ProviderFactory` 把五种 Kind 映射到各自 SDK 的 `IChatClient`；OpenAI 兼容用 OpenAI SDK 自定义 Endpoint，Azure OpenAI 用 `AzureOpenAIClient`，Anthropic 用 `AnthropicClient`，Gemini 用 `Google.GenAI.Client`，Ollama 用 `OllamaApiClient`。
- 自建搜索：`WebSearchService` 调用 Tavily/Brave/Serper 的 REST API，`WebSearchToolSet` 暴露 `web_search`。
- OTel：`TelemetryService.TryStart` 在 `otelEnabled` 时创建 `TracerProvider` 并添加 OTLP exporter；`AgentFactory` 在工作模式启用 Harness 的 OpenTelemetry 源「Mochi」。

## 测试策略

`TestSupport.cs` 提供 `TempDb`、`ScriptedChatClient`（队列化响应，可返回文本/工具调用/审批/异常）、`HangingChatClient`、`TestTools` 与 `AgentTestHost`。`AgentTestHost` 用 `TestTools.BuildAgent` 组装 Harness，用真实的 `ChatRunner` 驱动，因此测试覆盖真实的 SQLite 读写、审批存储、事件、工具循环与序列化，而不访问网络。

`ChatRunner` 已按职责拆分为主文件、`UserPromptBuilder.cs`、`ChatRunner.Cards.cs` 与 `ChatRunner.Branching.cs`：构建前先注册取消令牌，通过 `AgentBuildContext.RegisterDisposable` 释放每次创建的 `IChatClient`，审批策略/白名单/决定写入延后到 `BuildAgentAsync` 成功后执行。

`Stage7Tests` 覆盖卡片、Undo、Fork、Regenerate 与导出器；`HardeningTests` 补充 19 个回归测试（SSRF 拦截、悬空符号链接、DPAPI 解密告警、事务级联清理、MCP JSON 导入校验、构建失败不污染审批状态、待办校验、过期卡片恢复等）。当前 `tests/Mochi.Core.Tests` 共 72 个测试。

应用层回归使用本地 mock OpenAI SSE 服务（可脚本化工具调用与流式文本）、mock MCP stdio 服务、演示数据根目录与 UIA 自动化；截图使用演示数据生成。

## 打包

`scripts/package.ps1`：

1. 以 `WindowsPackageType=None`、`SelfContained=true`、`WindowsAppSDKSelfContained=true` 构建 Release；直接复制 build 输出（包含 `Mochi.pri`、XBF、Assets）作为绿色版，压缩为 `Mochi-win-x64.zip`。不使用 `dotnet publish`，因为 WinUI 的 PRI/XBF 在该路径下会缺失。
2. 以单项目 MSIX 构建 `Mochi.msix`（先不签名），再用 Windows SDK 的 `signtool` 签名；`-Unsigned` 时跳过签名。
3. 如果未指定 PFX，会创建不可导出私钥的一次性自签证书（默认 Subject `CN=truebigsand`，可用 `-CertificateSubject` 覆盖），直接使用证书存储指纹签名并导出公钥 `.cer`；若 `scripts/certs/Mochi-Dev.pfx` 存在且设置了 `MOCHI_PFX_PASSWORD`，优先使用它。临时证书在 `finally` 中释放并从存储移除。
4. 输出 `SHA256SUMS.txt`。

GitHub Actions 的 `CI` 在 push/PR 时运行 Core 测试与 App 无打包构建；`Release` 在 `v*` tag 时运行测试、打包、上传构建产物并创建 Release。配置 `MOCHI_PFX_BASE64`/`MOCHI_PFX_PASSWORD` 时签名；否则产出未签名 MSIX。

## 已知缺口

- `subagent_tasks` 表尚未被 MAF 后台代理写入；子代理结果只出现在工具轨迹中，且后台任务不跨进程重启持久化。
- `AgentTemplateRecord.ToolCategories` 与 `ModelProfileId` 字段目前保留在表中，运行时暂未按模板覆盖工具集或模型。
- WebView2 内容、部分第三方提供方、真实搜索、OTel 导出、MCP HTTP 以及桌宠的鼠标拖放未在本次环境中完整端到端验证；见验收文档。
- `settings` 键已集中到 `Mochi.Core.Data.SettingKeys`，但尚未建立跨版本迁移表；调整键名仍需兼容旧数据。
