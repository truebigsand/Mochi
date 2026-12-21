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

public sealed partial class NotesViewModel : ViewModelBase
{
    private readonly NoteRepository _notes;
    private readonly AppEventBus _events;
    private readonly IDialogService _dialogs;
    private readonly IUiDispatcher _dispatcher;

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

    public NotesViewModel(
        NoteRepository notes,
        AppEventBus events,
        IDialogService dialogs,
        IUiDispatcher dispatcher)
    {
        _notes = notes;
        _events = events;
        _dialogs = dialogs;
        _dispatcher = dispatcher;
        Track(_events.Subscribe<DataChangedEvent>(ev =>
        {
            if (ev.Kind == "notes")
            {
                _dispatcher.TryEnqueue(Refresh);
            }
        }));
    }

    public ObservableCollection<NoteRowViewModel> Notes { get; } = [];

    public void Refresh()
    {
        var query = SearchQuery.Trim();
        var items = query.Length == 0 ? _notes.List() : _notes.Search(query);
        Notes.Clear();
        foreach (var note in items)
        {
            Notes.Add(new NoteRowViewModel(note));
        }

        IsEmpty = Notes.Count == 0;
        if (Current is not null && items.All(n => n.Id != Current.Id))
        {
            // 搜索过滤或外部变更时，若有未保存修改且原笔记仍存在，保留当前编辑上下文防止误丢草稿。
            if (IsDirty && _notes.Get(Current.Id) is not null)
            {
                HasNote = true;
                return;
            }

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
        var created = _notes.Add("新笔记", "");
        _events.Publish(new DataChangedEvent("notes"));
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
        _notes.Update(updated);
        Current = _notes.Get(updated.Id);
        IsDirty = false;
        EditorMetaText = "已保存 · 刚刚";
        _events.Publish(new DataChangedEvent("notes"));
        Refresh();
    }

    public async Task<bool> ConfirmDiscardIfDirtyAsync()
    {
        if (!IsDirty) return true;
        return await _dialogs.ConfirmAsync("放弃未保存改动？", "当前笔记有未保存的编辑内容，切换将丢失改动。", "放弃改动", "继续编辑", danger: true);
    }

    public async Task<bool> DeleteCurrentAsync()
    {
        if (Current is null) return false;
        if (!await _dialogs.ConfirmAsync("删除笔记", $"确定删除「{Current.Title}」吗？", "删除", "取消", danger: true))
        {
            return false;
        }

        _notes.Delete(Current.Id);
        Current = null;
        IsDirty = false;
        HasNote = false;
        _events.Publish(new DataChangedEvent("notes"));
        Refresh();
        EditorMetaText = Current is null ? "选择或新建一篇笔记" : $"更新于 {AppUtilities.FormatRelativeTime(Current.UpdatedAt)}";
        return true;
    }

    public async Task ExportAsync(string title, string body)
    {
        if (Current is null) return;
        try
        {
            var fileName = AppUtilities.SanitizeFileName(title, "note") + ".md";
            var path = await _dialogs.PickSaveFileAsync(fileName, "Markdown 文件", ".md");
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
