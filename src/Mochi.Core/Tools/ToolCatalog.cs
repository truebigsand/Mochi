namespace Mochi.Core.Tools;

public sealed record ToolDescriptor(string Name, string Description, bool Daily, bool Work, ToolPolicyKind DefaultPolicy, bool IsReadOnly);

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
        new("clipboard_read", "读取剪贴板文本", true, true, ToolPolicyKind.Ask, false),
        new("clipboard_write", "写入剪贴板文本", true, true, ToolPolicyKind.Ask, false),
    ];

    public static ToolDescriptor? Find(string name) => All.FirstOrDefault(item => item.Name == name);
}
