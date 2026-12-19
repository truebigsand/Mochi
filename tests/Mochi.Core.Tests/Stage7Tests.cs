using System.Text.Json;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Data;

namespace Mochi.Core.Tests;

public class Stage7Tests
{
    private static ChatRunner CardRunner(AgentTestHost host)
        => new(
            host.Sessions,
            host.Approvals,
            host.Settings,
            host.Providers,
            host.Workspaces,
            host.Data,
            host.Clipboard,
            host.Policies,
            context => TestTools.BuildAgent(context, host.Chat, [TestTools.ShowCard(context)]),
            host.Events);

    private static string SpecJson(string title = "选择主题")
        => CardSpecCodec.Serialize(CardSpecCodec.Normalize(title,
        [
            new CardQuestion
            {
                Id = "theme",
                Question = "你喜欢哪个主题？",
                Type = "single",
                Options = [new CardOption { Label = "浅色", Description = "明亮" }, new CardOption { Label = "深色" }],
            },
            new CardQuestion
            {
                Id = "features",
                Question = "需要哪些功能？",
                Type = "multi",
                Required = false,
                Options = [new CardOption { Label = "搜索" }, new CardOption { Label = "导出" }],
            },
            new CardQuestion { Id = "confirm", Question = "确认继续？", Type = "confirm" },
        ]));

    [Fact]
    public void CardSpecNormalizesAndValidates()
    {
        var spec = CardSpecCodec.TryParse(SpecJson());
        Assert.NotNull(spec);
        Assert.Equal("选择主题", spec!.Title);
        Assert.Equal(3, spec.Questions.Count);
        Assert.Equal("single", spec.Questions[0].Type);
        Assert.Equal("multi", spec.Questions[1].Type);
        var confirm = spec.Questions[2];
        Assert.Equal("confirm", confirm.Type);
        Assert.Equal(["确认", "取消"], confirm.Options!.Select(option => option.Label).ToArray());

        Assert.Throws<ArgumentException>(() => CardSpecCodec.Normalize("x", [new CardQuestion { Question = "q", Type = "single" }]));
        Assert.Throws<ArgumentException>(() => CardSpecCodec.Normalize("x", [new CardQuestion { Question = "q", Type = "unknown", Options = [new CardOption { Label = "a" }, new CardOption { Label = "b" }] }]));
        var answers = CardSpecCodec.TryParseAnswers(CardSpecCodec.SerializeAnswers([new CardAnswer { Id = "theme", Values = ["浅色"] }]));
        Assert.Single(answers);
        Assert.Equal("浅色", answers[0].Values[0]);
    }

    [Fact]
    public async Task ShowCardWaitsForAnswerAndContinuesTurn()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        var spec = SpecJson();
        host.Chat
            .Respond(new FunctionCallContent("call-card", "show_card", new Dictionary<string, object?> { ["title"] = "选择主题", ["questions"] = spec }))
            .RespondText("已收到：浅色");
        var runner = CardRunner(host);
        var requested = new TaskCompletionSource<(string RequestId, string SessionId)>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Events.Published += sessionEvent =>
        {
            if (sessionEvent is MessageUpsertedEvent message)
            {
                var block = message.Message.Blocks.FirstOrDefault(item => item.Kind == BlockKind.Card && item.Decision == "pending");
                if (block?.RequestId is not null)
                {
                    requested.TrySetResult((block.RequestId, message.Message.SessionId));
                }
            }
        };

        var run = runner.RunTurnAsync(session.Id, AgentMode.Daily, "帮我选一下");
        var (requestId, sessionId) = await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(session.Id, sessionId);
        var waiting = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Streaming, waiting.Status);
        var card = waiting.Blocks.Single(item => item.Kind == BlockKind.Card);
        Assert.Equal("pending", card.Decision);
        Assert.Contains("theme", card.CardJson);
        Assert.Null(host.Sessions.GetLatestTurn(session.Id));

        var answer = CardSpecCodec.SerializeAnswers(
        [
            new CardAnswer { Id = "theme", Question = "你喜欢哪个主题？", Type = "single", Values = ["浅色"] },
            new CardAnswer { Id = "features", Question = "需要哪些功能？", Type = "multi", Values = ["搜索", "导出"] },
            new CardAnswer { Id = "confirm", Question = "确认继续？", Type = "confirm", Values = ["确认"] },
        ]);
        await runner.AnswerCardAsync(session.Id, requestId, answer);
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        var final = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Complete, final.Status);
        var answered = final.Blocks.Single(item => item.Kind == BlockKind.Card);
        Assert.Equal("answered", answered.Decision);
        Assert.Contains("浅色", answered.Result);
        Assert.Equal("done", answered.Status);
        Assert.Contains(final.Blocks, item => item.Kind == BlockKind.ToolResult && item.ToolName is null && item.Result!.Contains("浅色"));
        Assert.Contains(final.Blocks, item => item.Kind == BlockKind.Text && item.Text == "已收到：浅色");
        Assert.Equal(2, host.Chat.Calls);
        Assert.NotNull(host.Sessions.GetLatestTurn(session.Id));
        Assert.Contains(host.Seen.OfType<MessageUpsertedEvent>(), item => item.Message.Blocks.Any(block => block.Kind == BlockKind.Card && block.Decision == "answered"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.AnswerCardAsync(session.Id, requestId, answer));
    }

    [Fact]
    public async Task CancelWhileCardPendingExpiresCardAndInterrupts()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.Respond(new FunctionCallContent("call-card", "show_card", new Dictionary<string, object?> { ["title"] = "选择主题", ["questions"] = SpecJson() }));
        var runner = CardRunner(host);
        var requested = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Events.Published += sessionEvent =>
        {
            if (sessionEvent is MessageUpsertedEvent message)
            {
                var block = message.Message.Blocks.FirstOrDefault(item => item.Kind == BlockKind.Card && item.Decision == "pending");
                if (block?.RequestId is not null)
                {
                    requested.TrySetResult(block.RequestId);
                }
            }
        };

        var run = runner.RunTurnAsync(session.Id, AgentMode.Daily, "帮我选一下");
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await runner.CancelTurnAsync(session.Id);
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        var assistant = host.AssistantMessage(session.Id);
        Assert.Equal(MessageStatus.Interrupted, assistant.Status);
        var card = assistant.Blocks.Single(item => item.Kind == BlockKind.Card);
        Assert.Equal("expired", card.Decision);
        Assert.Null(host.Sessions.GetLatestTurn(session.Id));
    }

    [Fact]
    public async Task MochiToolSetShowCardNormalizesQuestionsAndAwaitsReply()
    {
        using var host = new AgentTestHost();
        string? capturedTitle = null;
        string? capturedJson = null;
        var context = new AgentBuildContext
        {
            SessionId = "s1",
            Mode = AgentMode.Daily,
            Profile = host.Profile,
            ApiKey = "sk-test",
            WorkingRoot = host.Temp.Root,
            DataRoot = host.Temp.Root,
            ToolPolicies = host.Policies,
            Data = host.Data,
            Sessions = host.Sessions,
            Clipboard = host.Clipboard,
            PathPolicy = new Mochi.Core.Security.PathPolicy(host.Temp.Root, []),
            RequestCard = (title, questions, _) =>
            {
                capturedTitle = title;
                capturedJson = questions;
                return Task.FromResult("{\"answers\":[]}");
            },
        };
        var tools = new Mochi.Core.Tools.MochiToolSet(context);
        var result = await tools.ShowCard(
            "主题",
            [new CardQuestion { Question = "选一个", Type = "single", Options = [new CardOption { Label = "A" }, new CardOption { Label = "B" }] }],
            CancellationToken.None);
        Assert.Equal("{\"answers\":[]}", result);
        Assert.Equal("主题", capturedTitle);
        var spec = CardSpecCodec.TryParse(capturedJson);
        Assert.NotNull(spec);
        Assert.Equal("single", spec!.Questions[0].Type);
        Assert.NotNull(Mochi.Core.Tools.ToolCatalog.Find("show_card"));
    }
    [Fact]
    public async Task UndoRemovesLaterMessagesAndTurnsThenContinuesFromRestoredSnapshot()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.RespondText("第一答").RespondText("第二答").RespondText("第三答");
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "第一问");
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "第二问");
        var before = host.Sessions.GetMessages(session.Id);
        Assert.Equal(4, before.Count);
        var firstSnapshot = host.Sessions.GetTurns(session.Id)[0].SnapshotJson;
        var secondUser = before[2];

        var restored = await host.Runner.UndoToBeforeUserMessageAsync(session.Id, secondUser.Seq);

        Assert.Equal("第二问", restored);
        var after = host.Sessions.GetMessages(session.Id);
        Assert.Equal(2, after.Count);
        Assert.Equal("第一问", after[0].Blocks.Single(block => block.Kind == BlockKind.Text).Text);
        Assert.Single(host.Sessions.GetTurns(session.Id));
        Assert.Equal(firstSnapshot, host.Sessions.GetSnapshot(session.Id));
        Assert.Contains(host.Seen, item => item is SessionResetEvent);

        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "继续");
        var continued = host.Sessions.GetMessages(session.Id);
        Assert.Equal(4, continued.Count);
        Assert.Equal("继续", continued[2].Blocks.Single(block => block.Kind == BlockKind.Text).Text);
        Assert.Contains(continued[3].Blocks, block => block.Kind == BlockKind.Text && block.Text == "第三答");
        Assert.Equal(2, host.Sessions.GetTurns(session.Id).Count);
        Assert.Equal(3, host.Chat.Calls);
    }

    [Fact]
    public async Task ForkCopiesMessagesAndSnapshotsAtCompletedBoundaries()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("原始会话", SessionOrigin.Daily);
        host.Chat.RespondText("答一").RespondText("答二");
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "问一");
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "问二");
        var messages = host.Sessions.GetMessages(session.Id);
        var firstAssistant = messages[1];
        var secondUser = messages[2];
        var firstTurn = host.Sessions.GetTurns(session.Id)[0];

        var forkBeforeSecond = await host.Runner.ForkFromMessageAsync(session.Id, secondUser.Seq);
        Assert.NotEqual(session.Id, forkBeforeSecond.Id);
        Assert.Contains("分支", forkBeforeSecond.Title);
        var forkMessages = host.Sessions.GetMessages(forkBeforeSecond.Id);
        Assert.Equal(2, forkMessages.Count);
        Assert.Equal("答一", forkMessages[1].Blocks.Single(block => block.Kind == BlockKind.Text).Text);
        Assert.Single(host.Sessions.GetTurns(forkBeforeSecond.Id));
        Assert.Equal(firstTurn.SnapshotJson, host.Sessions.GetSnapshot(forkBeforeSecond.Id));
        Assert.Equal(4, host.Sessions.GetMessages(session.Id).Count);

        var forkAfterAssistant = await host.Runner.ForkFromMessageAsync(session.Id, firstAssistant.Seq);
        Assert.Equal(2, host.Sessions.GetMessages(forkAfterAssistant.Id).Count);
        Assert.Equal(firstTurn.SnapshotJson, host.Sessions.GetSnapshot(forkAfterAssistant.Id));

        var emptyFork = await host.Runner.ForkFromMessageAsync(session.Id, messages[0].Seq);
        Assert.Empty(host.Sessions.GetMessages(emptyFork.Id));
        Assert.Empty(host.Sessions.GetTurns(emptyFork.Id));
        Assert.Null(host.Sessions.GetSnapshot(emptyFork.Id));
    }

    [Fact]
    public async Task RegenerateReusesUserMessageReferencesAndAttachments()
    {
        using var host = new AgentTestHost();
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        var note = host.Data.AddNote("参考笔记", "参考内容 ABC");
        var attachment = await host.Attachments.SaveBytesAsync(session.Id, "a.txt", System.Text.Encoding.UTF8.GetBytes("附件内容 XYZ"), "text/plain");
        host.Chat.RespondText("旧回答").RespondText("新回答");
        await host.Runner.RunTurnAsync(
            session.Id,
            AgentMode.Daily,
            "原问题",
            references: [new MessageReference("note", note.Id, note.Title)],
            attachments: [attachment]);
        var userMessage = host.Sessions.GetMessages(session.Id)[0];

        await host.Runner.RegenerateFromUserMessageAsync(session.Id, userMessage.Seq, AgentMode.Daily);

        var messages = host.Sessions.GetMessages(session.Id);
        Assert.Equal(2, messages.Count);
        Assert.Equal("原问题", messages[0].Blocks.Single(block => block.Kind == BlockKind.Text).Text);
        Assert.Contains(messages[0].Blocks, block => block.Kind == BlockKind.Reference && block.RefId == note.Id);
        Assert.Contains(messages[0].Blocks, block => block.Kind == BlockKind.Attachment && block.FileName == "a.txt");
        Assert.Contains(messages[1].Blocks, block => block.Kind == BlockKind.Text && block.Text == "新回答");
        Assert.DoesNotContain(messages[1].Blocks, block => block.Kind == BlockKind.Text && block.Text == "旧回答");
        Assert.Equal(2, host.Chat.Calls);
        var seenUser = host.Chat.Seen[1].Last(message => message.Role == ChatRole.User);
        Assert.Contains("参考内容 ABC", seenUser.Text);
        Assert.Contains("附件内容 XYZ", seenUser.Text);
        Assert.Single(host.Sessions.GetTurns(session.Id));
        Assert.NotNull(host.Sessions.GetSnapshot(session.Id));
    }

    [Fact]
    public async Task UndoRefusesWhileApprovalIsPending()
    {
        using var host = new AgentTestHost([new ApprovalRequiredAIFunction(TestTools.Echo())]);
        var session = host.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        host.Chat.Respond(TestTools.Call("call-1", "echo", "hi"));
        await host.Runner.RunTurnAsync(session.Id, AgentMode.Daily, "回显");
        var userMessage = host.Sessions.GetMessages(session.Id)[0];
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.Runner.UndoToBeforeUserMessageAsync(session.Id, userMessage.Seq));
    }
    [Fact]
    public void SessionExporterWritesMarkdownWithCardsAndAnswers()
    {
        var spec = CardSpecCodec.TryParse(SpecJson())!;
        var answers = CardSpecCodec.SerializeAnswers(
        [
            new CardAnswer { Id = "theme", Question = "你喜欢哪个主题？", Type = "single", Values = ["深色"] },
        ]);
        var session = new SessionRecord
        {
            Id = "s1",
            Title = "导出测试",
            Origin = SessionOrigin.Pet,
            UpdatedAt = 1700000000000,
        };
        var messages = new List<MessageRecord>
        {
            new() { Id = "m1", SessionId = "s1", Seq = 1, Role = MessageRole.User, Status = MessageStatus.Complete, Blocks = [new MessageBlock { Kind = BlockKind.Text, Text = "选一个主题" }] },
            new()
            {
                Id = "m2",
                SessionId = "s1",
                Seq = 2,
                Role = MessageRole.Assistant,
                Status = MessageStatus.Complete,
                Blocks =
                [
                    new MessageBlock { Kind = BlockKind.Text, Text = "这是回答。" },
                    new MessageBlock { Kind = BlockKind.Card, Text = spec.Title, CardJson = CardSpecCodec.Serialize(spec), Decision = "answered", Result = answers },
                    new MessageBlock { Kind = BlockKind.ToolCall, ToolName = "show_card" },
                ],
            },
        };

        var markdown = SessionExporter.ToMarkdown(session, messages);

        Assert.Contains("# 导出测试", markdown);
        Assert.Contains("来源：桌宠", markdown);
        Assert.Contains("## 用户", markdown);
        Assert.Contains("选一个主题", markdown);
        Assert.Contains("这是回答。", markdown);
        Assert.Contains("> 卡片：选择主题", markdown);
        Assert.Contains("> - 你喜欢哪个主题？：深色", markdown);
        Assert.DoesNotContain("show_card", markdown);
    }
}
