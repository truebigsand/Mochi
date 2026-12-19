namespace Mochi.Core.Tools;

public sealed record ToolDescriptor(string Name, string Description, bool Daily, bool Work, ToolPolicyKind DefaultPolicy, bool IsReadOnly);

public static class ToolCatalog
{
    public static readonly IReadOnlyList<ToolDescriptor> All =
    [
        new("get_current_time", "获取当前本地日期、时间和时区", Daily: true, Work: true, ToolPolicyKind.Allow, IsReadOnly: true),
    ];

    public static ToolDescriptor? Find(string name) => All.FirstOrDefault(item => item.Name == name);
}
