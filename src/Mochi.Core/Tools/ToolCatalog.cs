using Mochi.Core.Domain;

namespace Mochi.Core.Tools;

public static class ToolCatalog
{
    public static readonly IReadOnlyList<ToolDescriptor> All =
    [
        new("get_current_time", "获取当前本地日期、时间和时区", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("mochi_search", "跨速记、笔记、待办和对话搜索", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("captures_list", "列出速记", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("captures_read", "读取一条速记", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("captures_create", "新增速记", ToolCategory.Data, ToolGroups.Data, ToolRisk.Medium, ToolPolicy.Ask, true, true),
        new("captures_update", "修改速记", ToolCategory.Data, ToolGroups.Data, ToolRisk.Medium, ToolPolicy.Ask, true, true),
        new("captures_delete", "删除速记", ToolCategory.Data, ToolGroups.Data, ToolRisk.High, ToolPolicy.Ask, true, true),
        new("notes_list", "列出笔记", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("notes_read", "读取一篇笔记", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("notes_create", "新建笔记", ToolCategory.Data, ToolGroups.Data, ToolRisk.Medium, ToolPolicy.Ask, true, true),
        new("notes_update", "修改笔记", ToolCategory.Data, ToolGroups.Data, ToolRisk.Medium, ToolPolicy.Ask, true, true),
        new("notes_delete", "删除笔记", ToolCategory.Data, ToolGroups.Data, ToolRisk.High, ToolPolicy.Ask, true, true),
        new("todos_list", "列出待办", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("todos_create", "新建待办", ToolCategory.Data, ToolGroups.Data, ToolRisk.Medium, ToolPolicy.Ask, true, true),
        new("todos_update", "修改待办", ToolCategory.Data, ToolGroups.Data, ToolRisk.Medium, ToolPolicy.Ask, true, true),
        new("todos_delete", "删除待办", ToolCategory.Data, ToolGroups.Data, ToolRisk.High, ToolPolicy.Ask, true, true),
        new("conversations_list", "列出对话", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("conversations_read", "读取对话消息文本", ToolCategory.Data, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("clipboard_read", "读取剪贴板文本", ToolCategory.Data, ToolGroups.Data, ToolRisk.Medium, ToolPolicy.Ask, true, true),
        new("clipboard_write", "写入剪贴板文本", ToolCategory.Data, ToolGroups.Data, ToolRisk.Medium, ToolPolicy.Ask, true, true),
        new("show_card", "向用户展示交互卡片并等待作答", ToolCategory.Ui, ToolGroups.Data, ToolRisk.Low, ToolPolicy.Allow, true, true),

        new("list_dir", "列出目录内容", ToolCategory.Files, ToolGroups.Files, ToolRisk.Low, ToolPolicy.Allow, true, true, PathSensitive: true),
        new("glob", "递归按通配符查找文件", ToolCategory.Files, ToolGroups.Files, ToolRisk.Low, ToolPolicy.Allow, true, true, PathSensitive: true),
        new("grep", "在文本文件中按正则搜索", ToolCategory.Files, ToolGroups.Files, ToolRisk.Low, ToolPolicy.Allow, true, true, PathSensitive: true),
        new("read_file", "读取文本文件", ToolCategory.Files, ToolGroups.Files, ToolRisk.Low, ToolPolicy.Allow, true, true, PathSensitive: true),
        new("write_file", "写入或覆盖文本文件", ToolCategory.Files, ToolGroups.Files, ToolRisk.Medium, ToolPolicy.Ask, true, true, PathSensitive: true),
        new("replace_in_file", "精确替换文件文本", ToolCategory.Files, ToolGroups.Files, ToolRisk.Medium, ToolPolicy.Ask, true, true, PathSensitive: true),
        new("delete_path", "删除文件或目录", ToolCategory.Files, ToolGroups.Files, ToolRisk.High, ToolPolicy.Ask, true, true, PathSensitive: true),
        new("move_path", "移动或重命名文件或目录", ToolCategory.Files, ToolGroups.Files, ToolRisk.High, ToolPolicy.Ask, true, true, PathSensitive: true),

        new("run_shell", "在工作区根目录执行 PowerShell 命令", ToolCategory.Shell, ToolGroups.Shell, ToolRisk.High, ToolPolicy.Ask, true, true),

        new("web_fetch", "抓取网页或文本 URL", ToolCategory.Web, ToolGroups.Web, ToolRisk.Low, ToolPolicy.Allow, true, true),
        new("web_search", "使用已配置的搜索服务联网搜索", ToolCategory.Web, ToolGroups.Web, ToolRisk.Low, ToolPolicy.Allow, false, true),

        new("git_status", "查看 Git 状态", ToolCategory.Git, ToolGroups.Git, ToolRisk.Low, ToolPolicy.Allow, false, true),
        new("git_diff", "查看 Git 差异", ToolCategory.Git, ToolGroups.Git, ToolRisk.Low, ToolPolicy.Allow, false, true),
        new("git_log", "查看 Git 提交记录", ToolCategory.Git, ToolGroups.Git, ToolRisk.Low, ToolPolicy.Allow, false, true),
        new("git_add", "暂存文件", ToolCategory.Git, ToolGroups.Git, ToolRisk.Medium, ToolPolicy.Ask, false, true),
        new("git_commit", "提交改动", ToolCategory.Git, ToolGroups.Git, ToolRisk.Medium, ToolPolicy.Ask, false, true),
        new("git_checkout", "切换分支", ToolCategory.Git, ToolGroups.Git, ToolRisk.High, ToolPolicy.Ask, false, true),
        new("git_branch_create", "创建并切换分支", ToolCategory.Git, ToolGroups.Git, ToolRisk.Medium, ToolPolicy.Ask, false, true),
    ];

    public static ToolDescriptor? Find(string name)
        => All.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.Ordinal));
}
