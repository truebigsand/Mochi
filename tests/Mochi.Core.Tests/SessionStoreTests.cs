using Mochi.Core.Data;

namespace Mochi.Core.Tests;

public class SessionStoreTests
{
    [Fact]
    public void SessionMessagesTurnsAndSnapshotsRoundTrip()
    {
        using var temp = new TempDb();
        var store = new SessionStore(temp.Db);
        var session = store.CreateSession("", SessionOrigin.Daily);
        Assert.Equal("新对话", session.Title);
        Assert.Equal(SessionOrigin.Daily, session.Origin);
        Assert.Single(store.ListSessions());

        var seq = store.GetNextSeq(session.Id);
        Assert.Equal(1, seq);
        var user = new MessageRecord
        {
            Id = "m1",
            SessionId = session.Id,
            Seq = seq,
            Role = MessageRole.User,
            Blocks = [new MessageBlock { Kind = BlockKind.Text, Text = "你好" }],
            Status = MessageStatus.Complete,
            CreatedAt = SessionStore.NowMs(),
        };
        store.InsertMessage(user);
        var assistant = new MessageRecord
        {
            Id = "m2",
            SessionId = session.Id,
            Seq = 2,
            Role = MessageRole.Assistant,
            Status = MessageStatus.Complete,
            CreatedAt = SessionStore.NowMs(),
            Blocks =
            [
                new MessageBlock { Kind = BlockKind.Text, Text = "在" },
                new MessageBlock { Kind = BlockKind.ToolCall, CallId = "c1", ToolName = "echo", ArgsJson = "{\"text\":\"hi\"}", Status = "done" },
                new MessageBlock { Kind = BlockKind.ToolResult, CallId = "c1", Result = "echo:hi" },
            ],
        };
        store.InsertMessage(assistant);
        var messages = store.GetMessages(session.Id);
        Assert.Equal(2, messages.Count);
        Assert.Equal("你好", messages[0].Blocks[0].Text);
        Assert.Equal(3, messages[1].Blocks.Count);
        Assert.Equal("echo:hi", messages[1].Blocks[2].Result);

        session.Title = "新标题";
        session.Pinned = true;
        store.UpdateSession(session);
        Assert.Equal("新标题", store.GetSession(session.Id)!.Title);
        Assert.True(store.GetSession(session.Id)!.Pinned);

        store.SaveSnapshot(session.Id, "{\"snapshot\":1}");
        Assert.Equal("{\"snapshot\":1}", store.GetSnapshot(session.Id));
        store.SaveTurn(session.Id, 1, "{\"turn\":1}");
        store.SaveTurn(session.Id, 1, "{\"turn\":2}");
        var turn = store.GetLatestTurn(session.Id);
        Assert.NotNull(turn);
        Assert.Equal("{\"turn\":2}", turn!.SnapshotJson);
        Assert.Single(store.GetTurns(session.Id));

        store.SaveSnapshot(session.Id, "{\"snapshot\":2}");
        store.RestoreLatestCompletedSnapshot(session.Id);
        Assert.Equal("{\"turn\":2}", store.GetSnapshot(session.Id));

        store.DeleteSession(session.Id);
        Assert.Null(store.GetSession(session.Id));
        Assert.Empty(store.GetMessages(session.Id));
        Assert.Null(store.GetLatestTurn(session.Id));
    }

    [Fact]
    public void SearchSessionsMatchesTitleAndMessageContent()
    {
        using var temp = new TempDb();
        var store = new SessionStore(temp.Db);
        var first = store.CreateSession("alpha 计划", SessionOrigin.Daily);
        var second = store.CreateSession("另一个会话", SessionOrigin.Pet);
        store.InsertMessage(new MessageRecord
        {
            Id = "m-search",
            SessionId = second.Id,
            Seq = 1,
            Role = MessageRole.User,
            Blocks = [new MessageBlock { Kind = BlockKind.Text, Text = "包含 needle 的消息" }],
            Status = MessageStatus.Complete,
            CreatedAt = SessionStore.NowMs(),
        });

        Assert.Equal(first.Id, store.SearchSessions("alpha").Single().Id);
        Assert.Equal(second.Id, store.SearchSessions("needle").Single().Id);
        Assert.Empty(store.SearchSessions("不存在的内容"));
        Assert.Equal(2, store.SearchSessions("  ").Count);
        Assert.Empty(store.SearchSessions("%"));
    }

    [Fact]
    public void RecoverStreamingMessagesMarksThemInterrupted()
    {
        using var temp = new TempDb();
        var store = new SessionStore(temp.Db);
        var session = store.CreateSession("测试", SessionOrigin.Daily);
        store.InsertMessage(new MessageRecord
        {
            Id = "streaming",
            SessionId = session.Id,
            Seq = 1,
            Role = MessageRole.Assistant,
            Status = MessageStatus.Streaming,
            CreatedAt = SessionStore.NowMs(),
        });
        store.RecoverStreamingMessages();
        Assert.Equal(MessageStatus.Interrupted, store.GetMessage("streaming")!.Status);
        Assert.Equal(1, store.GetNextSeq(session.Id) - 1);
    }
}