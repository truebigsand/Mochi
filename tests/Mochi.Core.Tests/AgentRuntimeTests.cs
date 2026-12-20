using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Data;

namespace Mochi.Core.Tests;

public class AgentRuntimeTests
{
    [Fact]
    public async Task TextStreamIsPersistedAndEventsPublished()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.RespondText("你", "好", "，", "世界");

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "问候一下");

        var messages = host.Sessions.GetMessages(session.Id);
        Assert.Equal(2, messages.Count);
        Assert.Equal(MessageRole.User, messages[0].Role);
        Assert.Equal("问候一下", messages[0].Blocks[0].Text);
        Assert.Equal(MessageRole.Assistant, messages[1].Role);
        Assert.Equal(MessageStatus.Complete, messages[1].Status);
        Assert.Equal("你好，世界", messages[1].Blocks[0].Text);
        Assert.Equal("问候一下", host.Sessions.GetSession(session.Id)!.Title);
        Assert.NotNull(host.Sessions.GetLatestTurn(session.Id));
        Assert.NotNull(host.Sessions.GetSnapshot(session.Id));
        Assert.Equal(1, host.Chat.Calls);
        Assert.Contains(host.Seen, item => item is SessionChangedEvent);
        Assert.True(host.Seen.OfType<MessageUpsertedEvent>().Count() >= 3);
        Assert.Contains(host.Seen.OfType<MessageUpsertedEvent>(), item => item.Message.Status == MessageStatus.Complete);
    }

    [Fact]
    public async Task StaleModelProfileFallsBackToDefault()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        session.LastModelProfileId = "missing-profile";
        host.Sessions.UpdateSession(session);
        host.Chat.RespondText("回退成功");

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "测试回退");

        var assistant = host.AssistantMessage(session.Id);
        Assert.Equal("回退成功", assistant.Blocks[0].Text);
        Assert.Equal(host.Profile.Id, assistant.ModelProfileId);
        Assert.Equal(host.Profile.Id, host.Sessions.GetSession(session.Id)!.LastModelProfileId);
    }

    [Fact]
    public async Task PlainToolCallIsRecorded()
    {
        using var host = new AgentTestHost([TestTools.Echo()]);
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.Respond(TestTools.Call("call-1", "echo", "hi")).RespondText("完成了");

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "回显 hi");

        var assistant = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Complete, assistant.Status);
        var call = assistant.Blocks.Single(item => item.Kind == BlockKind.ToolCall);
        Assert.Equal("echo", call.ToolName);
        Assert.Equal("done", call.Status);
        Assert.Contains("hi", call.ArgsJson);
        var result = assistant.Blocks.Single(item => item.Kind == BlockKind.ToolResult);
        Assert.Equal("echo:hi", result.Result);
        Assert.False(result.IsError);
        Assert.Equal("完成了", assistant.Blocks[^1].Text);
        Assert.Equal(2, host.Chat.Calls);
        Assert.NotNull(host.Sessions.GetLatestTurn(session.Id));
    }

    [Fact]
    public async Task ApprovalAllowOnceCompletesTurn()
    {
        using var host = new AgentTestHost([new ApprovalRequiredAIFunction(TestTools.Echo())]);
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.Respond(TestTools.Call("call-1", "echo", "hi")).RespondText("好了");

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "回显 hi");

        var paused = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.WaitingApproval, paused.Status);
        var approval = paused.Blocks.Single(item => item.Kind == BlockKind.ApprovalRequest);
        Assert.Equal("pending", approval.Decision);
        Assert.Equal("echo", approval.ToolName);
        var request = host.Approvals.GetPendingForSession(session.Id).Single();
        Assert.Equal("echo", request.ToolName);
        Assert.Null(host.Sessions.GetLatestTurn(session.Id));
        Assert.NotNull(host.Sessions.GetSnapshot(session.Id));
        Assert.Equal(1, host.Chat.Calls);
        Assert.Equal(2, host.Sessions.GetMessages(session.Id).Count);

        await host.Runner.ResolveApprovalAsync(session.Id, request.RequestId, ApprovalDecision.Approved, ApprovalScope.Once, "可以");

        var final = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Complete, final.Status);
        var decided = final.Blocks.Single(item => item.Kind == BlockKind.ApprovalRequest);
        Assert.Equal("approved", decided.Decision);
        Assert.Equal("once", decided.Scope);
        Assert.Equal("echo:hi", final.Blocks.Single(item => item.Kind == BlockKind.ToolResult).Result);
        Assert.Contains(final.Blocks, item => item.Kind == BlockKind.Text && item.Text == "好了");
        Assert.Empty(host.Approvals.GetPendingForSession(session.Id));
        Assert.NotNull(host.Sessions.GetLatestTurn(session.Id));
        Assert.Equal(2, host.Chat.Calls);
    }

    [Fact]
    public async Task ApprovalDenyIsReportedToModel()
    {
        using var host = new AgentTestHost([new ApprovalRequiredAIFunction(TestTools.Echo())]);
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.Respond(TestTools.Call("call-1", "echo", "hi")).RespondText("已取消");
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "回显 hi");
        var request = host.Approvals.GetPendingForSession(session.Id).Single();

        await host.Runner.ResolveApprovalAsync(session.Id, request.RequestId, ApprovalDecision.Denied, ApprovalScope.Once, "不需要");

        var final = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Complete, final.Status);
        var decided = final.Blocks.Single(item => item.Kind == BlockKind.ApprovalRequest);
        Assert.Equal("denied", decided.Decision);
        var result = final.Blocks.Single(item => item.Kind == BlockKind.ToolResult);
        Assert.True(result.IsError);
        Assert.Contains("rejected", result.Result);
        Assert.Contains(final.Blocks, item => item.Kind == BlockKind.Text && item.Text == "已取消");
        Assert.Null(host.PolicyStore.GetOverride("echo"));
    }

    [Fact]
    public async Task ApprovalSessionScopeAutoApprovesNextCall()
    {
        using var host = new AgentTestHost([new ApprovalRequiredAIFunction(TestTools.Echo())]);
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat
            .Respond(TestTools.Call("call-1", "echo", "a")).RespondText("第一轮完成")
            .Respond(TestTools.Call("call-2", "echo", "b")).RespondText("第二轮完成");
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "第一轮");
        var request = host.Approvals.GetPendingForSession(session.Id).Single();
        await host.Runner.ResolveApprovalAsync(session.Id, request.RequestId, ApprovalDecision.Approved, ApprovalScope.Session, "本会话允许");
        Assert.Equal(MessageStatus.Complete, host.AssistantMessage(session.Id).Status);
        Assert.Null(host.PolicyStore.GetOverride("echo"));

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "第二轮");

        var messages = host.Sessions.GetMessages(session.Id);
        Assert.Equal(MessageStatus.Complete, messages[^1].Status);
        var results = messages.Where(message => message.Role == MessageRole.Assistant).SelectMany(message => message.Blocks).Where(item => item.Kind == BlockKind.ToolResult).ToList();
        Assert.Equal(2, results.Count);
        Assert.Contains(results, item => item.Result == "echo:a");
        Assert.Contains(results, item => item.Result == "echo:b");
        Assert.Empty(host.Approvals.GetPendingForSession(session.Id));
        Assert.Equal(4, host.Chat.Calls);
    }

    [Fact]
    public async Task ApprovalAlwaysScopePersistsPolicyAndAppliesToNewSession()
    {
        using var host = new AgentTestHost([new ApprovalRequiredAIFunction(TestTools.Echo())]);
        var first = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat
            .Respond(TestTools.Call("call-1", "echo", "a")).RespondText("第一轮完成")
            .Respond(TestTools.Call("call-2", "echo", "b")).RespondText("新会话完成");
        await host.Runner.RunTurnAsync(first.Id, AgentMode.Daily, "第一轮");
        var request = host.Approvals.GetPendingForSession(first.Id).Single();

        await host.Runner.ResolveApprovalAsync(first.Id, request.RequestId, ApprovalDecision.Approved, ApprovalScope.Always, "始终允许");

        Assert.Equal(ToolPolicyKind.Allow, host.PolicyStore.GetOverride("echo"));
        Assert.Equal(MessageStatus.Complete, host.AssistantMessage(first.Id).Status);
        var second = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        await host.Runner.RunTurnAsync(second.Id, AgentMode.Daily, "新会话");
        var final = host.AssistantMessage(second.Id);
        Assert.Equal(MessageStatus.Complete, final.Status);
        Assert.Equal("echo:b", final.Blocks.Single(item => item.Kind == BlockKind.ToolResult).Result);
        Assert.Empty(host.Approvals.GetPendingForSession(second.Id));
        Assert.Equal(4, host.Chat.Calls);
    }

    [Fact]
    public async Task PendingApprovalSurvivesRestart()
    {
        using var host = new AgentTestHost([new ApprovalRequiredAIFunction(TestTools.Echo())]);
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.Respond(TestTools.Call("call-1", "echo", "hi"));
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "回显 hi");
        var request = host.Approvals.GetPendingForSession(session.Id).Single();

        var resumedChat = new ScriptedChatClient().RespondText("恢复完成");
        var resumedRunner = host.NewRunner(resumedChat);
        await resumedRunner.ResolveApprovalAsync(session.Id, request.RequestId, ApprovalDecision.Approved, ApprovalScope.Once, "可以");

        var final = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Complete, final.Status);
        Assert.Equal("echo:hi", final.Blocks.Single(item => item.Kind == BlockKind.ToolResult).Result);
        Assert.Contains(final.Blocks, item => item.Kind == BlockKind.Text && item.Text == "恢复完成");
        Assert.Equal(1, resumedChat.Calls);
        Assert.NotNull(host.Sessions.GetLatestTurn(session.Id));
    }

    [Fact]
    public async Task MultipleApprovalsAreSurfacedSequentially()
    {
        using var host = new AgentTestHost(
        [
            new ApprovalRequiredAIFunction(TestTools.Echo("echo")),
            new ApprovalRequiredAIFunction(TestTools.Echo("echo2")),
        ]);
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat
            .Respond(TestTools.Call("c1", "echo", "a"), TestTools.Call("c2", "echo2", "b"))
            .RespondText("都完成");

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "两个都做");
        var first = host.Approvals.GetPendingForSession(session.Id).Single();
        Assert.Equal("echo", first.ToolName);
        await host.Runner.ResolveApprovalAsync(session.Id, first.RequestId, ApprovalDecision.Approved, ApprovalScope.Once);

        var mid = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.WaitingApproval, mid.Status);
        var second = host.Approvals.GetPendingForSession(session.Id).Single();
        Assert.Equal("echo2", second.ToolName);
        Assert.Equal(1, host.Chat.Calls);
        await host.Runner.ResolveApprovalAsync(session.Id, second.RequestId, ApprovalDecision.Approved, ApprovalScope.Once);

        var final = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Complete, final.Status);
        Assert.Equal(2, final.Blocks.Count(item => item.Kind == BlockKind.ToolResult));
        Assert.Contains(final.Blocks, item => item.Kind == BlockKind.ToolResult && item.Result == "echo:a");
        Assert.Contains(final.Blocks, item => item.Kind == BlockKind.ToolResult && item.Result == "echo2:b");
        Assert.Contains(final.Blocks, item => item.Kind == BlockKind.Text && item.Text == "都完成");
        Assert.Equal(2, host.Chat.Calls);
        Assert.Empty(host.Approvals.GetPendingForSession(session.Id));
    }

    [Fact]
    public async Task CancelPendingApprovalRollsBackAndAllowsNextTurn()
    {
        using var host = new AgentTestHost([new ApprovalRequiredAIFunction(TestTools.Echo())]);
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.Respond(TestTools.Call("call-1", "echo", "hi")).RespondText("之后完成");
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "回显 hi");
        Assert.Single(host.Approvals.GetPendingForSession(session.Id));

        await host.Runner.CancelTurnAsync(session.Id);

        var assistant = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Interrupted, assistant.Status);
        Assert.Equal("expired", assistant.Blocks.Single(item => item.Kind == BlockKind.ApprovalRequest).Decision);
        Assert.Empty(host.Approvals.GetPendingForSession(session.Id));
        Assert.Null(host.Sessions.GetSnapshot(session.Id));
        Assert.Null(host.Sessions.GetLatestTurn(session.Id));

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "重新开始");
        Assert.Equal(MessageStatus.Complete, host.AssistantMessage(session.Id).Status);
        Assert.Contains("之后完成", host.AssistantMessage(session.Id).Blocks.Where(item => item.Kind == BlockKind.Text).Select(item => item.Text));
    }

    [Fact]
    public async Task FailureMarksMessageFailedAndRestoresSnapshot()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.Fail(new InvalidOperationException("boom")).RespondText("恢复");

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "出错");

        var failed = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Failed, failed.Status);
        Assert.Equal("boom", failed.Blocks.Single(item => item.Kind == BlockKind.Error).ErrorMessage);
        Assert.Null(host.Sessions.GetSnapshot(session.Id));
        Assert.Null(host.Sessions.GetLatestTurn(session.Id));

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "再来");
        var ok = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Complete, ok.Status);
        Assert.Contains(ok.Blocks, item => item.Kind == BlockKind.Text && item.Text == "恢复");
        Assert.NotNull(host.Sessions.GetSnapshot(session.Id));
    }

    [Fact]
    public async Task ReferencesAndAttachmentsAreIncludedInPrompt()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        var note = host.Data.AddNote("参考笔记", "参考内容 ABC");
        var textAttachment = await host.Attachments.SaveBytesAsync(session.Id, "a.txt", System.Text.Encoding.UTF8.GetBytes("附件内容 XYZ"), "text/plain");
        var imageAttachment = await host.Attachments.SaveBytesAsync(session.Id, "b.png", [1, 2, 3, 4], "image/png");
        host.Chat.RespondText("收到");

        await host.Runner.RunTurnAsync(
            session.Id,
            AgentMode.Daily,
            "总结一下",
            profileId: null,
            references: [new MessageReference("note", note.Id, note.Title)],
            attachments: [textAttachment, imageAttachment]);

        Assert.Equal(1, host.Chat.Calls);
        var seen = host.Chat.Seen[0];
        var userMessage = seen.Last(message => message.Role == ChatRole.User);
        Assert.Contains("参考内容 ABC", userMessage.Text);
        Assert.Contains("附件内容 XYZ", userMessage.Text);
        Assert.Contains("总结一下", userMessage.Text);
        Assert.Contains(userMessage.Contents, content => content is DataContent data && data.MediaType == "image/png");
        var persisted = host.Sessions.GetMessages(session.Id).First(message => message.Role == MessageRole.User);
        Assert.Contains(persisted.Blocks, block => block.Kind == BlockKind.Reference && block.RefId == note.Id && block.Text == "参考笔记");
        Assert.Equal(2, persisted.Blocks.Count(block => block.Kind == BlockKind.Attachment));
        Assert.Contains(persisted.Blocks, block => block.Kind == BlockKind.Text && block.Text == "总结一下");
        Assert.Equal(MessageStatus.Complete, host.AssistantMessage(session.Id).Status);
    }

    [Fact]
    public async Task CancellingActiveRunMarksInterrupted()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        var hanging = new HangingChatClient();
        var runner = host.NewRunner(hanging);

        var task = runner.RunTurnAsync(session.Id, AgentMode.Daily, "慢慢来");
        await hanging.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await runner.CancelTurnAsync(session.Id);
        await task.WaitAsync(TimeSpan.FromSeconds(10));

        var assistant = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Interrupted, assistant.Status);
        Assert.Null(host.Sessions.GetSnapshot(session.Id));
        Assert.Null(host.Sessions.GetLatestTurn(session.Id));
    }
}