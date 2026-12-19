namespace Mochi.Core.Tools;

public sealed record ToolDescriptor(string Name, string Description, bool Daily, bool Work, ToolPolicyKind DefaultPolicy, bool IsReadOnly, bool PathSensitive = false);

public static class ToolCatalog
{
    public static readonly IReadOnlyList<ToolDescriptor> All =
    [
        new("get_current_time", "获取当前本地日期、时间和时区", true, true, ToolPolicyKind.Allow, true),
        new("mochi_search", "跨笔记、待办、碎片和会话搜索", true, true, ToolPolicyKind.Allow, true),
        new("notes_list", "列出笔记", true, true, ToolPolicyKind.Allow, true),
        new("notes_read", "读取一篇笔记", true, true, ToolPolicyKind.Allow, true),
        new("notes_create", "新建笔记", true, true, ToolPolicyKind.Ask, false),
        new("notes_update", "修改笔记", true, true, ToolPolicyKind.Ask, false),
        new("notes_delete", "删除笔记", true, true, ToolPolicyKind.Ask, false),
        new("todos_list", "列出待办", true, true, ToolPolicyKind.Allow, true),
        new("todos_create", "新建待办", true, true, ToolPolicyKind.Ask, false),
        new("todos_update", "修改待办", true, true, ToolPolicyKind.Ask, false),
        new("todos_delete", "删除待办", true, true, ToolPolicyKind.Ask, false),
        new("fragments_list", "列出碎片记录", true, true, ToolPolicyKind.Allow, true),
        new("fragments_read", "读取一条碎片记录", true, true, ToolPolicyKind.Allow, true),
        new("fragments_create", "新增碎片记录", true, true, ToolPolicyKind.Ask, false),
        new("fragments_update", "修改碎片记录", true, true, ToolPolicyKind.Ask, false),
        new("fragments_delete", "删除碎片记录", true, true, ToolPolicyKind.Ask, false),
        new("sessions_list", "列出会话", true, true, ToolPolicyKind.Allow, true),
        new("sessions_read", "读取会话中的消息文本", true, true, ToolPolicyKind.Allow, true),
        new("show_card", "向用户展示交互卡片并等待作答", true, true, ToolPolicyKind.Allow, true),
        new("clipboard_read", "读取剪贴板文本", true, true, ToolPolicyKind.Ask, false),
        new("clipboard_write", "写入剪贴板文本", true, true, ToolPolicyKind.Ask, false),
        new("list_dir", "列出目录内容", true, true, ToolPolicyKind.Allow, true, true),
        new("glob", "递归按通配符查找文件", true, true, ToolPolicyKind.Allow, true, true),
        new("grep", "在文本文件中按正则搜索", true, true, ToolPolicyKind.Allow, true, true),
        new("read_file", "读取文本文件", true, true, ToolPolicyKind.Allow, true, true),
        new("write_file", "写入或覆盖文本文件", true, true, ToolPolicyKind.Ask, false, true),
        new("replace_in_file", "精确替换文件文本", true, true, ToolPolicyKind.Ask, false, true),
        new("delete_path", "删除文件或目录", true, true, ToolPolicyKind.Ask, false, true),
        new("move_path", "移动或重命名文件或目录", true, true, ToolPolicyKind.Ask, false, true),
        new("run_shell", "在根目录执行 PowerShell 命令", true, true, ToolPolicyKind.Ask, false),
        new("web_fetch", "抓取网页或文本 URL", true, true, ToolPolicyKind.Allow, true),
        new("web_search", "使用配置的搜索服务联网搜索", false, true, ToolPolicyKind.Allow, true),
        new("git_status", "查看 Git 状态", false, true, ToolPolicyKind.Allow, true),
        new("git_diff", "查看 Git 差异", false, true, ToolPolicyKind.Allow, true),
        new("git_log", "查看 Git 提交记录", false, true, ToolPolicyKind.Allow, true),
        new("git_add", "暂存文件", false, true, ToolPolicyKind.Ask, false),
        new("git_commit", "提交改动", false, true, ToolPolicyKind.Ask, false),
        new("git_checkout", "切换分支", false, true, ToolPolicyKind.Ask, false),
        new("git_branch_create", "创建并切换分支", false, true, ToolPolicyKind.Ask, false),
    ];

    public static ToolDescriptor? Find(string name) => All.FirstOrDefault(item => item.Name == name);
}