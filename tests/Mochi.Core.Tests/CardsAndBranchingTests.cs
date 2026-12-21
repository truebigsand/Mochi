using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tests;

public sealed class CardsAndBranchingTests
{
    [Fact]
    public void CardSpecCodecValidatesAndNormalizes()
    {
        Assert.Throws<ArgumentException>(() => CardSpecCodec.Normalize("空", []));
        Assert.Throws<ArgumentException>(() => CardSpecCodec.Normalize("无效", [new CardQuestion { Question = "Q", Type = "single", Options = [new CardOption { Label = "OnlyOne" }] }]));
        Assert.Throws<ArgumentException>(() => CardSpecCodec.Normalize("未知", [new CardQuestion { Question = "Q", Type = "slider" }]));

        var spec = CardSpecCodec.Normalize("确认操作", [new CardQuestion { Question = "继续吗？", Type = "confirm" }]);
        Assert.Equal(2, spec.Questions[0].Options!.Count);

        var json = CardSpecCodec.Serialize(spec);
        var parsed = CardSpecCodec.TryParse(json);
        Assert.NotNull(parsed);
        Assert.Equal("确认操作", parsed!.Title);

        var answerJson = CardSpecCodec.SerializeAnswers([new CardAnswer { Id = "q1", Question = "继续吗？", Type = "confirm", Values = ["确认"] }]);
        Assert.Equal("确认", CardSpecCodec.TryParseAnswers(answerJson).Single().Values.Single());
    }

    [Fact]
    public async Task UndoForkAndRegenerateWorkWithSnapshotsAndAttachments()
    {
        using var harness = new TestHarness();
        harness.Providers.Add("Mock", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "mock-1", "k");
        var replyCounter = 0;

        var engine = harness.CreateEngine(_ =>
        {
            var client = new ScriptedChatClient((_, _, _) =>
            {
                var text = $"回复#{Interlocked.Increment(ref replyCounter)}";
                return SingleUpdate(text);
            });
            return client.AsHarnessAgent(new HarnessAgentOptions
            {
                Name = "Mock",
                DisableFileMemory = true,
                DisableWebSearch = true,
                DisableTodoProvider = true,
                DisableAgentModeProvider = true,
                DisableAgentSkillsProvider = true,
                DisableOpenTelemetry = true,
            });
        });

        var conv = harness.Conversations.Create("Branch", AppMode.Daily);
        var attachmentPath = harness.Root.Child("sample.txt");
        File.WriteAllText(attachmentPath, "attached content");
        var stored = await harness.Attachments.SaveFileAsync(conv.Id, attachmentPath);

        await engine.RunTurnAsync(conv.Id, "第一问", attachments: [stored]);
        await engine.RunTurnAsync(conv.Id, "第二问");

        var fork = await engine.ForkFromUserMessageAsync(conv.Id, 1);
        Assert.Equal(2, harness.Conversations.GetMessages(fork.Id).Count);
        Assert.Contains("分叉", fork.Title);

        var restoredText = await engine.UndoToBeforeUserMessageAsync(conv.Id, 3);
        Assert.Equal("第二问", restoredText);
        Assert.Equal(2, harness.Conversations.GetMessages(conv.Id).Count);

        await engine.RegenerateFromUserMessageAsync(conv.Id, 1);
        var afterRegen = harness.Conversations.GetMessages(conv.Id);
        Assert.Equal(2, afterRegen.Count);
        Assert.Contains("回复#3", afterRegen[1].Blocks[0].Text);

        var md = SessionExporter.ToMarkdown(harness.Conversations.Get(conv.Id)!, afterRegen);
        Assert.Contains("# ", md);
        Assert.Contains("第一问", md);
        Assert.Contains("回复#3", md);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> SingleUpdate(string text)
    {
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, text);
    }
}
