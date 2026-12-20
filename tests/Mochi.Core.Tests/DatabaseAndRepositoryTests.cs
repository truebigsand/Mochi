using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.Core.Tests;

public sealed class DatabaseAndRepositoryTests
{
    [Fact]
    public void SchemaVersionIsOneAndForeignKeysWork()
    {
        using var harness = new TestHarness();
        using (var conn = harness.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
        }

        var ws = harness.Workspaces.Add("Demo", harness.WorkRoot);
        var provider = harness.Providers.Add("Default", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "gpt-test", "secret-1");
        var conv = harness.Conversations.Create("Test", AppMode.Work, workspaceId: ws.Id, providerId: provider.Id, enabledToolGroups: [ToolGroups.Data, ToolGroups.Files]);
        var tpl = harness.Templates.Add("Reviewer", "desc", "instructions", provider.Id);

        harness.Conversations.AppendMessage(conv.Id, MessageRole.User, MessageStatus.Complete, [new MessageBlock { Kind = BlockKind.Text, Text = "hello" }]);
        harness.Conversations.SaveTurn(conv.Id, 1, "{}");

        Assert.Equal([ToolGroups.Data, ToolGroups.Files], harness.Conversations.Get(conv.Id)!.EnabledToolGroups);

        harness.Workspaces.Delete(ws.Id);
        Assert.Null(harness.Conversations.Get(conv.Id)!.WorkspaceId);

        harness.Providers.Delete(provider.Id);
        Assert.Null(harness.Conversations.Get(conv.Id)!.ProviderId);
        Assert.Null(harness.Templates.Get(tpl.Id)!.ProviderId);

        harness.Conversations.Delete(conv.Id);
        Assert.Empty(harness.Conversations.GetMessages(conv.Id));
        Assert.Empty(harness.Conversations.GetTurnsUpTo(conv.Id, 10));
    }

    [Fact]
    public void ProviderDefaultSwitchIsTransactionalAndUnique()
    {
        using var harness = new TestHarness();
        var first = harness.Providers.Add("First", ProviderKind.OpenAICompatible, "https://a.invalid/v1", "m1", "k1");
        var second = harness.Providers.Add("Second", ProviderKind.Ollama, "http://localhost:11434", "llama3", "");

        Assert.True(first.IsDefault);
        Assert.False(second.IsDefault);
        Assert.Equal(first.Id, harness.Providers.GetDefault()!.Id);

        harness.Providers.SetDefault(second.Id);
        Assert.Equal(second.Id, harness.Providers.GetDefault()!.Id);
        Assert.Equal(1, harness.Providers.List().Count(p => p.IsDefault));
    }

    [Fact]
    public void RecoverStreamingMessagesExpiresPendingCardsAndRunningTools()
    {
        using var harness = new TestHarness();
        var conv = harness.Conversations.Create("Crash", AppMode.Daily);
        harness.Conversations.AppendMessage(conv.Id, MessageRole.Assistant, MessageStatus.Streaming,
        [
            new MessageBlock { Kind = BlockKind.ToolCall, CallId = "c1", ToolName = "read_file", Status = "running" },
            new MessageBlock { Kind = BlockKind.Card, RequestId = "r1", Decision = "pending", Status = "pending" },
        ]);

        var recovered = harness.Conversations.RecoverStreamingMessages();
        Assert.Equal(1, recovered);

        var msg = harness.Conversations.GetMessages(conv.Id).Single();
        Assert.Equal(MessageStatus.Interrupted, msg.Status);
        Assert.Equal("interrupted", msg.Blocks[0].Status);
        Assert.Equal("expired", msg.Blocks[1].Decision);
    }

    [Fact]
    public void SlashCommandsProtectBuiltinsAndTemplatesSeedOnlyOnce()
    {
        using var harness = new TestHarness();
        harness.SlashCommands.EnsureBuiltins();
        harness.SlashCommands.EnsureBuiltins();
        var builtins = harness.SlashCommands.List();
        Assert.True(builtins.Count >= 3);

        var first = builtins.First(c => c.Builtin);
        Assert.Throws<InvalidOperationException>(() => harness.SlashCommands.Update(first with { Name = "Renamed" }));
        harness.SlashCommands.Delete(first.Id);
        Assert.NotNull(harness.SlashCommands.Get(first.Id));

        harness.Templates.EnsureDefaults();
        var seeded = harness.Templates.List();
        Assert.Equal(3, seeded.Count);
        foreach (var item in seeded)
        {
            harness.Templates.Delete(item.Id);
        }

        harness.Templates.EnsureDefaults();
        Assert.Empty(harness.Templates.List());
    }

    [Fact]
    public void CapturesNotesTodosSearchEscapesLikeWildcardsAndBackupWorks()
    {
        using var harness = new TestHarness();
        harness.Captures.Add("progress 100%_done", CaptureSource.Manual, null, "tag1");
        harness.Captures.Add("other entry", CaptureSource.Manual);
        Assert.Single(harness.Captures.Search("100%_"));

        var note = harness.Notes.Add("周报", "内容 A_B%C", "work");
        Assert.Single(harness.Notes.Search("A_B%"));
        harness.Notes.Update(note with { Title = "周报更新" });
        Assert.Equal("周报更新", harness.Notes.Get(note.Id)!.Title);

        var todo = harness.Todos.Add("提交作业", "细节", SqliteUtil.EndOfLocalDayMs(DateTime.Today));
        Assert.Throws<ArgumentException>(() => harness.Todos.SetStatus(todo.Id, "invalid"));
        harness.Todos.SetStatus(todo.Id, TodoStatuses.Done);
        Assert.NotNull(harness.Todos.Get(todo.Id)!.CompletedAt);

        var backupPath = harness.Root.Child("backup", "mochi.db");
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        harness.Database.BackupTo(backupPath);
        Assert.True(File.Exists(backupPath));
        Assert.True(new FileInfo(backupPath).Length > 0);
    }
}
