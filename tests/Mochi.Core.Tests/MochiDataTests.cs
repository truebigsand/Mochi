using Mochi.Core;
using Mochi.Core.Data;

namespace Mochi.Core.Tests;

public class MochiDataTests
{
    [Fact]
    public void FragmentsNotesAndTodosRoundTrip()
    {
        using var temp = new TempDb();
        var store = new MochiDataStore(temp.Db);
        var changed = new List<string>();
        store.Changed += kind => changed.Add(kind);

        var fragment = store.AddFragment(FragmentSource.Manual, "今天想到一个点子", tags: "灵感");
        Assert.Equal("今天想到一个点子", store.GetFragment(fragment.Id)!.Text);
        Assert.Single(store.SearchFragments("点子"));
        Assert.Single(store.ListFragmentsByLocalDay(DateTime.Today));
        store.UpdateFragment(fragment with { Text = "改过的内容", Tags = "整理" });
        Assert.Equal("改过的内容", store.GetFragment(fragment.Id)!.Text);
        Assert.True(store.DeleteFragment(fragment.Id));
        Assert.Null(store.GetFragment(fragment.Id));

        var note = store.AddNote("周报草稿", "# 本周\n\n- 完成 A", tags: "周报", sourceSessionId: "s1");
        Assert.Equal("周报草稿", store.GetNote(note.Id)!.Title);
        Assert.Single(store.SearchNotes("完成 A"));
        store.UpdateNote(note with { Title = "周报", ContentMd = "更新后的正文" });
        Assert.Equal("更新后的正文", store.GetNote(note.Id)!.ContentMd);
        Assert.Single(store.ListNotes());
        Assert.True(store.DeleteNote(note.Id));

        var open = store.AddTodo("买牛奶", notes: "低脂", tags: "生活", sourceSessionId: "s1");
        var second = store.AddTodo("写报告");
        Assert.Equal(2, store.ListTodos(TodoStatuses.Open).Count);
        store.SetTodoStatus(open.Id, TodoStatuses.Done);
        Assert.Equal(TodoStatuses.Done, store.GetTodo(open.Id)!.Status);
        Assert.NotNull(store.GetTodo(open.Id)!.CompletedAt);
        Assert.Single(store.ListTodos(TodoStatuses.Open));
        Assert.Single(store.ListTodos(TodoStatuses.Done));
        Assert.Single(store.SearchTodos("报告"));
        store.UpdateTodo(second with { Title = "写周报", Status = TodoStatuses.Done, CompletedAt = SessionStore.NowMs() });
        Assert.Equal("写周报", store.GetTodo(second.Id)!.Title);
        store.SetTodoStatus(second.Id, TodoStatuses.Open);
        Assert.Null(store.GetTodo(second.Id)!.CompletedAt);
        Assert.True(store.DeleteTodo(second.Id));
        Assert.Null(store.GetTodo(second.Id));

        Assert.Contains("fragments", changed);
        Assert.Contains("notes", changed);
        Assert.Contains("todos", changed);
    }

    [Fact]
    public void SlashCommandsSeedBuiltinsAndAllowCustomCommands()
    {
        using var temp = new TempDb();
        var store = new SlashCommandStore(temp.Db);
        store.EnsureBuiltins();
        store.EnsureBuiltins();
        var builtins = store.List();
        Assert.Equal(3, builtins.Count);
        Assert.All(builtins, command => Assert.True(command.Builtin));

        var custom = store.Add("我的模板", "描述", "请按模板处理：");
        Assert.False(custom.Builtin);
        store.Update(custom with { Name = "我的模板 2", Prompt = "新的提示词" });
        Assert.Equal("新的提示词", store.Get(custom.Id)!.Prompt);
        store.Delete(custom.Id);
        Assert.Null(store.Get(custom.Id));
        var builtinId = builtins[0].Id;
        store.Delete(builtinId);
        Assert.NotNull(store.Get(builtinId));
    }
}
