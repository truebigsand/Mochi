using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public class MochiToolsTests
{
    private static AgentBuildContext CreateContext(AgentTestHost host) => new()
    {
        SessionId = "session-1",
        Mode = AgentMode.Daily,
        Profile = host.Profile,
        ApiKey = "sk-test",
        WorkingRoot = host.Temp.Root,
        DataRoot = host.Temp.Root,
        ToolPolicies = host.Policies,
        Data = host.Data,
        Sessions = host.Sessions,
        Clipboard = host.Clipboard,
        PathPolicy = new Mochi.Core.Security.PathPolicy(host.Temp.Root),
    };

    private static AIFunction Function(AgentTestHost host, string name)
        => ToolFactory.Build(CreateContext(host)).OfType<AIFunction>().Single(tool => tool.Name == name);

    [Fact]
    public async Task NoteTodoFragmentToolsOperateOnStore()
    {
        using var host = new AgentTestHost();
        host.Policies.SetOverride("notes_create", ToolPolicyKind.Allow);
        host.Policies.SetOverride("todos_create", ToolPolicyKind.Allow);
        host.Policies.SetOverride("todos_update", ToolPolicyKind.Allow);
        host.Policies.SetOverride("fragments_create", ToolPolicyKind.Allow);

        var created = await Function(host, "notes_create").InvokeAsync(new AIFunctionArguments
        {
            ["title"] = "测试笔记",
            ["contentMarkdown"] = "这是正文",
            ["tags"] = "测试",
        });
        Assert.Contains("已创建笔记", created?.ToString() ?? "");
        var note = host.Data.ListNotes().Single();
        Assert.Equal("测试笔记", note.Title);
        Assert.Equal("session-1", note.SourceSessionId);
        Assert.Contains("测试笔记", (await Function(host, "notes_list").InvokeAsync(new AIFunctionArguments()))?.ToString() ?? "");
        Assert.Contains("这是正文", (await Function(host, "notes_read").InvokeAsync(new AIFunctionArguments { ["id"] = note.Id }))?.ToString() ?? "");

        var todoResult = await Function(host, "todos_create").InvokeAsync(new AIFunctionArguments
        {
            ["title"] = "写完测试",
            ["notes"] = "今天完成",
        });
        Assert.Contains("已创建待办", todoResult?.ToString() ?? "");
        var todo = host.Data.ListTodos().Single();
        var updateResult = await Function(host, "todos_update").InvokeAsync(new AIFunctionArguments
        {
            ["id"] = todo.Id,
            ["status"] = "done",
        });
        Assert.Contains("已更新待办", updateResult?.ToString() ?? "");
        Assert.Equal(TodoStatuses.Done, host.Data.GetTodo(todo.Id)!.Status);
        Assert.Contains("写完测试", (await Function(host, "todos_list").InvokeAsync(new AIFunctionArguments { ["status"] = "all" }))?.ToString() ?? "");

        var fragmentResult = await Function(host, "fragments_create").InvokeAsync(new AIFunctionArguments
        {
            ["text"] = "一条测试碎片",
            ["tags"] = "灵感",
        });
        Assert.Contains("已新增碎片记录", fragmentResult?.ToString() ?? "");
        Assert.Contains("一条测试碎片", (await Function(host, "fragments_list").InvokeAsync(new AIFunctionArguments()))?.ToString() ?? "");
        Assert.Contains("一条测试碎片", (await Function(host, "mochi_search").InvokeAsync(new AIFunctionArguments { ["query"] = "测试碎片" }))?.ToString() ?? "");
    }

    [Fact]
    public async Task TodoToolsHandleDueDate()
    {
        using var host = new AgentTestHost();
        host.Policies.SetOverride("todos_create", ToolPolicyKind.Allow);
        host.Policies.SetOverride("todos_update", ToolPolicyKind.Allow);

        var created = await Function(host, "todos_create").InvokeAsync(new AIFunctionArguments
        {
            ["title"] = "交报告",
            ["dueDate"] = "2026-12-31",
        });
        Assert.Contains("已创建待办", created?.ToString() ?? "");
        var todo = host.Data.ListTodos().Single();
        Assert.NotNull(todo.DueDate);
        var local = DateTimeOffset.FromUnixTimeMilliseconds(todo.DueDate!.Value).ToLocalTime();
        Assert.Equal("2026-12-31", local.ToString("yyyy-MM-dd"));
        Assert.Equal("23:59", local.ToString("HH:mm"));

        var listed = await Function(host, "todos_list").InvokeAsync(new AIFunctionArguments { ["status"] = "all" });
        Assert.Contains("到期=2026-12-31", listed?.ToString() ?? "");

        var invalid = await Function(host, "todos_create").InvokeAsync(new AIFunctionArguments
        {
            ["title"] = "坏日期",
            ["dueDate"] = "2026/12/31",
        });
        Assert.Contains("错误：到期日格式应为 yyyy-MM-dd。", invalid?.ToString() ?? "");
        Assert.Single(host.Data.ListTodos());

        var cleared = await Function(host, "todos_update").InvokeAsync(new AIFunctionArguments
        {
            ["id"] = todo.Id,
            ["dueDate"] = "-",
        });
        Assert.Contains("已更新待办", cleared?.ToString() ?? "");
        Assert.Null(host.Data.GetTodo(todo.Id)!.DueDate);
    }

    [Fact]
    public async Task WriteToolsRequireApprovalByDefaultAndReadToolsDoNot()
    {
        using var host = new AgentTestHost();
        var tools = ToolFactory.Build(CreateContext(host));
        var noteCreate = tools.Single(tool => ((AIFunction)tool).Name == "notes_create");
        var noteList = tools.Single(tool => ((AIFunction)tool).Name == "notes_list");
        Assert.IsType<ApprovalRequiredAIFunction>(noteCreate);
        Assert.IsNotType<ApprovalRequiredAIFunction>(noteList);
        Assert.Contains(tools, tool => tool is ApprovalRequiredAIFunction && ((AIFunction)tool).Name == "notes_delete");

        host.Policies.SetOverride("notes_create", ToolPolicyKind.Deny);
        var filtered = ToolFactory.Build(CreateContext(host));
        Assert.DoesNotContain(filtered, tool => ((AIFunction)tool).Name == "notes_create");
    }
}