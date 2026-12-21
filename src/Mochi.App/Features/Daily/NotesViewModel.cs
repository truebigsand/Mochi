using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Daily;

public sealed class NoteRowViewModel(NoteItem note)
{
    public NoteItem Note { get; } = note;
    public string Id => Note.Id;
    public string Title => Note.Title;
    public string Preview
    {
        get
        {
            var text = Note.BodyMd.ReplaceLineEndings(" ").Trim();
            if (text.Length > 42) text = text[..42] + "…";
            return string.IsNullOrWhiteSpace(text) ? AppUtilities.FormatRelativeTime(Note.UpdatedAt) : text;
        }
    }
}

public sealed partial class NotesViewModel(
    NoteRepository notes,
    AppEventBus events,
    IDialogService dialogs) : ViewModelBase
{
    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private NoteItem? _current;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _hasNote;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _editorMetaText = "选择或新建一篇笔记";

    public ObservableCollection<NoteRowViewModel> Notes { get; } = [];

    public void Refresh()
    {
        var query = SearchQuery.Trim();
        var items = query.Length == 0 ? notes.List() : notes.Search(query);
        Notes.Clear();
        foreach (var note in items)
        {
            Notes.Add(new NoteRowViewModel(note));
        }

        IsEmpty = Notes.Count == 0;
        if (Current is not null && items.All(n => n.Id != Current.Id))
        {
            Current = items.FirstOrDefault();
        }
        else if (Current is null && items.Count > 0)
        {
            Current = items[0];
        }

        HasNote = Current is not null;
    }

    public NoteItem CreateNote()
    {
        var created = notes.Add("新笔记", "");
        events.Publish(new DataChangedEvent("notes"));
        Current = created;
        HasNote = true;
        IsDirty = false;
        EditorMetaText = $"更新于 {AppUtilities.FormatRelativeTime(created.UpdatedAt)}";
        Refresh();
        return created;
    }

    public void SelectNote(NoteItem? note)
    {
        Current = note;
        HasNote = note is not null;
        IsDirty = false;
        EditorMetaText = note is null
            ? "选择或新建一篇笔记"
            : $"更新于 {AppUtilities.FormatRelativeTime(note.UpdatedAt)}";
    }

    public void MarkDirty()
    {
        IsDirty = true;
        EditorMetaText = "有未保存更改";
    }

    public void SaveCurrent(string title, string tags, string body)
    {
        if (Current is null) return;
        var updated = Current with
        {
            Title = string.IsNullOrWhiteSpace(title) ? "无标题笔记" : title.Trim(),
            Tags = tags.Trim(),
            BodyMd = body,
        };
        notes.Update(updated);
        Current = notes.Get(updated.Id);
        IsDirty = false;
        EditorMetaText = "已保存 · 刚刚";
        events.Publish(new DataChangedEvent("notes"));
        Refresh();
    }

    public async Task<bool> ConfirmDiscardIfDirtyAsync()
    {
        if (!IsDirty) return true;
        return await dialogs.ConfirmAsync("放弃未保存改动？", "当前笔记有未保存的编辑内容，切换将丢失改动。", "放弃改动", "继续编辑", danger: true);
    }

    public async Task<bool> DeleteCurrentAsync()
    {
        if (Current is null) return false;
        if (!await dialogs.ConfirmAsync("删除笔记", $"确定删除「{Current.Title}」吗？", "删除", "取消", danger: true))
        {
            return false;
        }

        notes.Delete(Current.Id);
        Current = null;
        IsDirty = false;
        HasNote = false;
        events.Publish(new DataChangedEvent("notes"));
        Refresh();
        EditorMetaText = Current is null ? "选择或新建一篇笔记" : $"更新于 {AppUtilities.FormatRelativeTime(Current.UpdatedAt)}";
        return true;
    }

    public async Task ExportAsync(string title, string body)
    {
        if (Current is null) return;
        try
        {
            var path = await dialogs.PickSaveFileAsync(title.Trim() + ".md", "Markdown 文件", ".md");
            if (path is null) return;
            var md = $"# {title.Trim()}\n\n{body}\n";
            await File.WriteAllTextAsync(path, md);
            EditorMetaText = "已导出到 " + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            EditorMetaText = "导出失败：" + ex.Message;
        }
    }
}
