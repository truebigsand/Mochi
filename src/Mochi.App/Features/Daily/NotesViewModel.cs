using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.App.Features.Daily;

public sealed class NoteRowViewModel(NoteItem note)
{
    public NoteItem Note { get; } = note;
    public string Id => Note.Id;
    public string Title => Note.Title;
    public string TagSummary => AppUtilities.SplitTags(Note.Tags) is { Count: > 0 } tags
        ? string.Join(" · ", tags.Take(3))
        : "";
    public bool HasTags => TagSummary.Length > 0;
    public bool HasAttachment => !string.IsNullOrWhiteSpace(Note.AttachmentPath);

    public string Preview
    {
        get
        {
            var text = Note.BodyMd.ReplaceLineEndings(" ").Trim();
            if (text.Length > 42) text = text[..42] + "…";
            return string.IsNullOrWhiteSpace(text) ? AppUtilities.FormatRelativeTime(Note.UpdatedAt) : text;
        }
    }

    public string TimeText => AppUtilities.FormatRelativeTime(Note.UpdatedAt);
}

public sealed partial class NotesViewModel : ViewModelBase
{
    public const string AllTagsOption = "全部标签";

    private readonly NoteRepository _notes;
    private readonly TodoRepository _todos;
    private readonly AppEventBus _events;
    private readonly IClipboardService _clipboard;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<NotesViewModel>? _logger;

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _selectedTag = AllTagsOption;

    [ObservableProperty]
    private string _sortMode = "updated";

    [ObservableProperty]
    private string _viewMode = "split";

    [ObservableProperty]
    private NoteItem? _current;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _hasNote;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _isError;

    [ObservableProperty]
    private string _countText = "";

    [ObservableProperty]
    private string _editorMetaText = "选择或新建一篇笔记";

    [ObservableProperty]
    private string _statsText = "";

    [ObservableProperty]
    private bool _hasAttachment;

    [ObservableProperty]
    private string _attachmentName = "";

    [ObservableProperty]
    private string _attachmentMeta = "";

    public NotesViewModel(
        NoteRepository notes,
        TodoRepository todos,
        AppEventBus events,
        IClipboardService clipboard,
        IDialogService dialogs,
        INavigationService navigation,
        IUiDispatcher dispatcher,
        ILogger<NotesViewModel>? logger = null)
    {
        _notes = notes;
        _todos = todos;
        _events = events;
        _clipboard = clipboard;
        _dialogs = dialogs;
        _navigation = navigation;
        _dispatcher = dispatcher;
        _logger = logger;
        Track(_events.Subscribe<DataChangedEvent>(ev =>
        {
            if (ev.Kind == "notes")
            {
                _dispatcher.TryEnqueue(Refresh);
            }
        }));
    }

    public event Action? TagsRefreshed;

    public ObservableCollection<NoteRowViewModel> Notes { get; } = [];
    public ObservableCollection<string> AvailableTags { get; } = [AllTagsOption];

    partial void OnCurrentChanged(NoteItem? value)
    {
        var has = !string.IsNullOrWhiteSpace(value?.AttachmentPath);
        HasAttachment = has;
        if (has && value is not null)
        {
            var name = !string.IsNullOrWhiteSpace(value.AttachmentName)
                ? value.AttachmentName!
                : Path.GetFileName(value.AttachmentPath!);
            AttachmentName = name;
            AttachmentMeta = AttachmentUiHelper.FormatFileMeta(value.AttachmentPath, name, value.MediaType);
        }
        else
        {
            AttachmentName = "";
            AttachmentMeta = "";
        }
    }

    public void Refresh()
    {
        var allItems = _notes.List(limit: 500);
        RefreshAvailableTags(allItems);

        var query = SearchQuery.Trim();
        var items = query.Length == 0 ? allItems : _notes.Search(query, limit: 300);

        if (!string.IsNullOrWhiteSpace(SelectedTag) && SelectedTag != AllTagsOption)
        {
            items = items.Where(n => AppUtilities.SplitTags(n.Tags).Contains(SelectedTag, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        items = SortMode switch
        {
            "created" => items.OrderByDescending(n => n.CreatedAt).ToList(),
            "title" => items.OrderBy(n => n.Title, StringComparer.CurrentCultureIgnoreCase).ThenByDescending(n => n.UpdatedAt).ToList(),
            _ => items.OrderByDescending(n => n.UpdatedAt).ToList(),
        };

        Notes.Clear();
        foreach (var note in items)
        {
            Notes.Add(new NoteRowViewModel(note));
        }

        IsEmpty = Notes.Count == 0;
        CountText = items.Count == allItems.Count
            ? $"共 {allItems.Count} 篇"
            : $"显示 {items.Count} / {allItems.Count} 篇";

        if (Current is not null)
        {
            var latest = allItems.FirstOrDefault(n => n.Id == Current.Id) ?? _notes.Get(Current.Id);
            if (latest is not null)
            {
                if (!IsDirty)
                {
                    Current = latest;
                }

                HasNote = true;
                return;
            }

            Current = items.FirstOrDefault();
        }
        else if (items.Count > 0)
        {
            Current = items[0];
        }

        HasNote = Current is not null;
    }

    public NoteItem CreateNote()
    {
        var created = _notes.Add("新笔记", "");
        Current = created;
        HasNote = true;
        IsDirty = false;
        IsError = false;
        EditorMetaText = $"更新于 {AppUtilities.FormatRelativeTime(created.UpdatedAt)}";
        UpdateStats(created.BodyMd);
        _events.Publish(new DataChangedEvent("notes"));
        Refresh();
        return created;
    }

    public NoteItem? DuplicateNote(NoteItem source)
    {
        var title = source.Title.EndsWith("（副本）", StringComparison.Ordinal)
            ? source.Title
            : $"{source.Title}（副本）";
        var copy = _notes.Add(
            title,
            source.BodyMd,
            source.Tags,
            source.SourceConversationId,
            source.AttachmentPath,
            source.AttachmentName,
            source.MediaType);
        _events.Publish(new DataChangedEvent("notes"));
        Refresh();
        EditorMetaText = $"已创建副本：{copy.Title}";
        IsError = false;
        return copy;
    }

    public void SelectNote(NoteItem? note)
    {
        Current = note;
        HasNote = note is not null;
        IsDirty = false;
        IsError = false;
        EditorMetaText = note is null
            ? "选择或新建一篇笔记"
            : $"更新于 {AppUtilities.FormatRelativeTime(note.UpdatedAt)}";
        UpdateStats(note?.BodyMd ?? "");
    }

    public void MarkDirty(string body)
    {
        IsDirty = true;
        IsError = false;
        EditorMetaText = "未保存更改…";
        UpdateStats(body);
    }

    public void UpdateStats(string body)
    {
        if (Current is null)
        {
            StatsText = "";
            return;
        }

        var charCount = body.Length;
        var lineCount = body.Length == 0 ? 1 : body.Split('\n').Length;
        StatsText = $"{charCount} 字 · {lineCount} 行 · 更新于 {AppUtilities.FormatRelativeTime(Current.UpdatedAt)}";
    }

    public bool SaveCurrent(string title, string tags, string body, bool isAutoSave = false)
    {
        if (Current is null) return false;
        try
        {
            var updated = Current with
            {
                Title = string.IsNullOrWhiteSpace(title) ? "无标题笔记" : title.Trim(),
                Tags = AppUtilities.NormalizeTags(tags),
                BodyMd = body,
            };
            _notes.Update(updated);
            Current = _notes.Get(updated.Id) ?? updated;
            IsDirty = false;
            IsError = false;
            var time = DateTime.Now.ToString("HH:mm:ss");
            EditorMetaText = isAutoSave ? $"已自动保存 · {time}" : $"已保存 · {time}";
            UpdateStats(body);
            _events.Publish(new DataChangedEvent("notes"));
            Refresh();
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "保存笔记失败。");
            IsError = true;
            EditorMetaText = "保存失败：" + ex.Message;
            return false;
        }
    }

    public async Task ClearAttachmentAsync()
    {
        if (Current is null || !HasAttachment) return;
        if (!await _dialogs.ConfirmAsync("移除附件关联", $"确定解除与「{AttachmentName}」的关联吗？（原文件可在「数据与备份」清理）", "移除", "取消", danger: true))
        {
            return;
        }

        var updated = Current with
        {
            AttachmentPath = null,
            AttachmentName = null,
            MediaType = null,
        };
        _notes.Update(updated);
        Current = _notes.Get(updated.Id) ?? updated;
        IsError = false;
        EditorMetaText = "已移除附件关联";
        _events.Publish(new DataChangedEvent("notes"));
        Refresh();
    }

    public async Task<bool> DeleteCurrentAsync()
    {
        if (Current is null) return false;
        return await DeleteNoteAsync(Current);
    }

    public async Task<bool> DeleteNoteAsync(NoteItem target)
    {
        if (!await _dialogs.ConfirmAsync("删除笔记", $"确定删除「{target.Title}」吗？", "删除", "取消", danger: true))
        {
            return false;
        }

        var deletingCurrent = Current?.Id == target.Id;
        _notes.Delete(target.Id);
        if (deletingCurrent)
        {
            Current = null;
            IsDirty = false;
            HasNote = false;
        }

        _events.Publish(new DataChangedEvent("notes"));
        Refresh();
        if (deletingCurrent)
        {
            EditorMetaText = Current is null ? "选择或新建一篇笔记" : $"更新于 {AppUtilities.FormatRelativeTime(Current.UpdatedAt)}";
            UpdateStats(Current?.BodyMd ?? "");
        }

        return true;
    }

    public void CopyMarkdown(string title, string body)
    {
        try
        {
            var md = BuildMarkdownDocument(title, body);
            _clipboard.WriteText(md);
            IsError = false;
            EditorMetaText = "已复制 Markdown";
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "复制笔记失败。");
            IsError = true;
            EditorMetaText = "复制失败：" + ex.Message;
        }
    }

    public void ConvertToTodo(NoteItem note)
    {
        var title = note.Title.Length > 48 ? note.Title[..48] : note.Title;
        _todos.Add(
            title,
            note.BodyMd,
            null,
            note.Tags,
            note.SourceConversationId,
            note.AttachmentPath,
            note.AttachmentName,
            note.MediaType);
        _events.Publish(new DataChangedEvent("todos"));
        IsError = false;
        EditorMetaText = $"已转为待办：{title}";
    }

    public void AskAssistant(string action, NoteItem? target = null)
    {
        var note = target ?? Current;
        if (note is null) return;
        var reference = new MessageReference("note", note.Id, note.Title);
        var prompt = action switch
        {
            "summarize" => "请总结这篇笔记的核心要点、关键结论和待确认问题。",
            "polish" => "请润色改写这篇笔记，保持原意并让结构更清晰、表达更自然；改动较大前先给出对比。",
            "expand" => "请基于这篇笔记的现有脉络续写并扩充细节，补充具体例子或步骤。",
            "tags" => "请根据这篇笔记的内容推荐 3 到 5 个简洁准确的标签；确认后再调用工具写入。",
            "todos" => "请从这篇笔记中提取可执行的待办事项（含建议截止日期与标签），先列给我确认后再创建。",
            _ => "请结合这篇笔记的内容（如有附件可一并读取）和我继续讨论。",
        };
        _navigation.OpenDailyChatWithDraft(prompt, [reference]);
    }

    public void SendToChat(NoteItem note) => AskAssistant("chat", note);

    public void ReportError(string message)
    {
        IsError = true;
        EditorMetaText = message;
    }

    public async Task ExportAsync(string title, string body)
    {
        if (Current is null) return;
        try
        {
            var fileName = AppUtilities.SanitizeFileName(title, "note") + ".md";
            var path = await _dialogs.PickSaveFileAsync(fileName, "Markdown 文件", ".md");
            if (path is null) return;
            await File.WriteAllTextAsync(path, BuildMarkdownDocument(title, body));
            IsError = false;
            EditorMetaText = "已导出到 " + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "导出笔记失败。");
            IsError = true;
            EditorMetaText = "导出失败：" + ex.Message;
        }
    }

    private void RefreshAvailableTags(IReadOnlyList<NoteItem> allItems)
    {
        var tags = allItems
            .SelectMany(n => AppUtilities.SplitTags(n.Tags))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var desired = new List<string>(tags.Count + 1) { AllTagsOption };
        desired.AddRange(tags);

        if (!AvailableTags.SequenceEqual(desired, StringComparer.Ordinal))
        {
            AvailableTags.Clear();
            foreach (var tag in desired)
            {
                AvailableTags.Add(tag);
            }
        }

        if (!AvailableTags.Contains(SelectedTag))
        {
            SelectedTag = AllTagsOption;
        }

        TagsRefreshed?.Invoke();
    }

    private static string BuildMarkdownDocument(string title, string body)
    {
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? "无标题笔记" : title.Trim();
        return string.IsNullOrEmpty(body) ? $"# {cleanTitle}\n" : $"# {cleanTitle}\n\n{body}\n";
    }
}
