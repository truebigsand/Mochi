using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tests;

public sealed class SessionEngineTests
{
    [Fact]
    public async Task StreamingTurnPersistsMessagesTitleAndSnapshot()
    {
        using var harness = new TestHarness();
        harness.Providers.Add("Mock", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "mock-1", "k");
        var engine = harness.CreateEngine(_ =>
        {
            var client = new ScriptedChatClient((_, _, _) =>
                AsyncUpdates(new ChatResponseUpdate(ChatRole.Assistant, "你好，"), new ChatResponseUpdate(ChatRole.Assistant, "世界！")));
            return client.AsHarnessAgent(new HarnessAgentOptions { Name = "Mock", DisableFileMemory = true, DisableWebSearch = true, DisableTodoProvider = true, DisableAgentModeProvider = true, DisableAgentSkillsProvider = true, DisableOpenTelemetry = true });
        });

        var conv = harness.Conversations.Create(PromptComposer.DefaultTitle, AppMode.Daily);
        await engine.RunTurnAsync(conv.Id, "请帮我总结今天的计划");

        var updated = harness.Conversations.Get(conv.Id)!;
        Assert.Equal("请帮我总结今天的计划", updated.Title);
        Assert.NotNull(updated.SnapshotJson);

        var messages = harness.Conversations.GetMessages(conv.Id);
        Assert.Equal(2, messages.Count);
        Assert.Equal(MessageStatus.Complete, messages[1].Status);
        Assert.Equal("你好，世界！", messages[1].Blocks[0].Text);
    }

    [Fact]
    public async Task ApprovalPauseResumeAndAuditLogWorkEndToEnd()
    {
        using var harness = new TestHarness();
        harness.Providers.Add("Mock", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "mock-1", "k");
        var auditEvents = new List<string>();
        harness.Events.Published += ev =>
        {
            if (ev is AuditChangedEvent a)
            {
                auditEvents.Add(a.ConversationId);
            }
        };

        var invoked = 0;
        var tool = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(
            (string text) =>
            {
                invoked++;
                return "done:" + text;
            },
            "dangerous_op",
            "需要审批的测试工具"));

        var engine = harness.CreateEngine(ctx =>
        {
            var callStep = 0;
            var client = new ScriptedChatClient((messages, _, _) =>
            {
                if (messages.Any(m => m.Contents.OfType<FunctionResultContent>().Any()))
                {
                    return AsyncUpdates(new ChatResponseUpdate(ChatRole.Assistant, "执行完成"));
                }

                callStep++;
                return AsyncUpdates(new ChatResponseUpdate(ChatRole.Assistant,
                    [new FunctionCallContent("call_" + callStep, "dangerous_op", new Dictionary<string, object?> { ["text"] = "hello" })]));
            });

            return client.AsHarnessAgent(new HarnessAgentOptions
            {
                Name = "Mock",
                ChatOptions = new ChatOptions { Tools = [tool] },
                DisableFileMemory = true,
                DisableWebSearch = true,
                DisableTodoProvider = true,
                DisableAgentModeProvider = true,
                DisableAgentSkillsProvider = true,
                DisableOpenTelemetry = true,
                ToolApprovalAgentOptions = new ToolApprovalAgentOptions
                {
                    AutoApprovalRules = [r => ValueTask.FromResult(ctx.ToolPolicies.ShouldAutoApprove(r.FunctionCallContent, ctx.PathGuard, ctx.SessionAllowTools))],
                },
            });
        });

        var conv = harness.Conversations.Create("Approval", AppMode.Work);
        await engine.RunTurnAsync(conv.Id, "跑一下");

        var pending = harness.Approvals.ListPending(conv.Id);
        Assert.Single(pending);
        Assert.Equal(0, invoked);

        await engine.ResolveApprovalAsync(conv.Id, pending[0].RequestId, ApprovalDecision.Approved, ApprovalScope.Session);

        Assert.Equal(1, invoked);
        Assert.Empty(harness.Approvals.ListPending(conv.Id));
        Assert.Contains(conv.Id, auditEvents);
        var audits = engine.ListAuditEntries(conv.Id);
        Assert.Contains(audits, e => e.Kind == "approval" && e.ToolName == "dangerous_op" && e.Decision == "approved" && e.Scope == "session");
    }

    [Fact]
    public async Task BuildFailureOnApprovalExpiresApprovalWithoutMutatingPolicy()
    {
        using var harness = new TestHarness();
        harness.Providers.Add("Mock", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "mock-1", "k");
        var shouldFail = false;
        var tool = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(() => "ok", "write_demo", "demo"));

        var engine = harness.CreateEngine(ctx =>
        {
            if (shouldFail)
            {
                throw new InvalidOperationException("模拟构建失败");
            }

            var client = new ScriptedChatClient((_, _, _) =>
                AsyncUpdates(new ChatResponseUpdate(ChatRole.Assistant,
                    [new FunctionCallContent("c1", "write_demo", new Dictionary<string, object?>())])));
            return client.AsHarnessAgent(new HarnessAgentOptions
            {
                Name = "Mock",
                ChatOptions = new ChatOptions { Tools = [tool] },
                DisableFileMemory = true,
                DisableWebSearch = true,
                DisableTodoProvider = true,
                DisableAgentModeProvider = true,
                DisableAgentSkillsProvider = true,
                DisableOpenTelemetry = true,
            });
        });

        var conv = harness.Conversations.Create("FailSafe", AppMode.Work);
        await engine.RunTurnAsync(conv.Id, "start");
        var pending = harness.Approvals.ListPending(conv.Id).Single();

        shouldFail = true;
        await engine.ResolveApprovalAsync(conv.Id, pending.RequestId, ApprovalDecision.Approved, ApprovalScope.Always);

        Assert.Empty(harness.Approvals.ListPending(conv.Id));
        Assert.Equal("expired", harness.Approvals.GetByRequestId(conv.Id, pending.RequestId)?.Decision);
        Assert.Null(harness.Policies.GetOverride("write_demo"));
        var last = harness.Conversations.GetMessages(conv.Id).Last();
        Assert.Equal(MessageStatus.Failed, last.Status);
        var reqBlock = last.Blocks.Single(b => b.Kind == BlockKind.ApprovalRequest);
        Assert.Equal("expired", reqBlock.Decision);
        Assert.Equal("done", reqBlock.Status);
    }

    [Fact]
    public async Task CancelTurnOnPendingApprovalMarksExpired()
    {
        using var harness = new TestHarness();
        harness.Providers.Add("Mock", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "mock-1", "k");
        var tool = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(() => "ok", "op_cancel", "demo"));

        var engine = harness.CreateEngine(_ =>
        {
            var client = new ScriptedChatClient((_, _, _) =>
                AsyncUpdates(new ChatResponseUpdate(ChatRole.Assistant,
                    [new FunctionCallContent("c1", "op_cancel", new Dictionary<string, object?>())])));
            return client.AsHarnessAgent(new HarnessAgentOptions
            {
                Name = "Mock",
                ChatOptions = new ChatOptions { Tools = [tool] },
                DisableFileMemory = true,
                DisableWebSearch = true,
                DisableTodoProvider = true,
                DisableAgentModeProvider = true,
                DisableAgentSkillsProvider = true,
                DisableOpenTelemetry = true,
            });
        });

        var conv = harness.Conversations.Create("Cancel", AppMode.Work);
        await engine.RunTurnAsync(conv.Id, "start");
        Assert.Single(harness.Approvals.ListPending(conv.Id));

        await engine.CancelTurnAsync(conv.Id);
        Assert.Empty(harness.Approvals.ListPending(conv.Id));
        var last = harness.Conversations.GetMessages(conv.Id).Last();
        Assert.Equal(MessageStatus.Interrupted, last.Status);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> AsyncUpdates(params ChatResponseUpdate[] items)
    {
        foreach (var item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }
}
