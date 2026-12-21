using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.App.Features.Daily;

public sealed partial class CaptureRowViewModel : ObservableObject
{
    private readonly AttachmentStore? _attachments;
    private bool _snippetLoaded;
    private string? _textSnippet;

    public CaptureRowViewModel(CaptureItem item, bool isSelected, AttachmentStore? attachments = null)
    {
        Item = item;
        _isSelected = isSelected;
        _attachments = attachments;
        TagList = AppUtilities.SplitTags(item.Tags);
    }

    public CaptureItem Item { get; }
    public string Id => Item.Id;
    public string Text => Item.Text;
    public bool HasText => !string.IsNullOrWhiteSpace(Item.Text);
    public string? AttachmentPath => Item.AttachmentPath;
    public bool HasAttachment => !string.IsNullOrWhiteSpace(Item.AttachmentPath);
    public string AttachmentName => !string.IsNullOrWhiteSpace(Item.AttachmentName)
        ? Item.AttachmentName!
        : (HasAttachment ? Path.GetFileName(Item.AttachmentPath!) : "");
    public string? MediaType => Item.MediaType;
    public bool IsImage => HasAttachment && AttachmentStore.IsImageMedia(AttachmentName, MediaType);
    public bool IsTextPreviewable => HasAttachment && !IsImage && AttachmentStore.IsTextPreviewable(AttachmentName, MediaType);
    public bool IsOtherFile => HasAttachment && !IsImage && !IsTextPreviewable;
    public string AttachmentMeta => HasAttachment ? AttachmentUiHelper.FormatFileMeta(AttachmentPath, AttachmentName, MediaType) : "";
    public string? TextSnippet
    {
        get
        {
            if (!_snippetLoaded)
            {
                _snippetLoaded = true;
                if (IsTextPreviewable && _attachments is not null)
                {
                    _textSnippet = AttachmentUiHelper.BuildInlineSnippet(_attachments, AttachmentPath, AttachmentName, MediaType, maxLines: 3);
                }
            }

            return _textSnippet;
        }
    }

    public bool HasTextSnippet => !string.IsNullOrEmpty(TextSnippet);
    public IReadOnlyList<string> TagList { get; }
    public bool HasTags => TagList.Count > 0;

    public string MetaText
    {
        get
        {
            var edited = Item.UpdatedAt > Item.CreatedAt + 1000 ? " · 已编辑" : "";
            return $"{AppUtilities.CaptureSourceLabel(Item.Source)} · {AppUtilities.FormatRelativeTime(Item.CreatedAt)}{edited}";
        }
    }

    [ObservableProperty]
    private bool _isSelected;
}

public sealed partial class CapturesViewModel : ViewModelBase
{
    public const string AllTagsOption = "全部标签";
    private const int MaxChatReferences = 20;

    private sealed record ConvertUndoRecord(string Kind, List<CaptureItem> DeletedCaptures, List<string> CreatedIds);

    private readonly CaptureRepository _captures;
    private readonly NoteRepository _notes;
    private readonly TodoRepository _todos;
    private readonly AttachmentStore _attachments;
    private readonly AppEventBus _events;
    private readonly IClipboardService _clipboard;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<CapturesViewModel>? _logger;
    private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);
    private ConvertUndoRecord? _lastUndo;

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _rangeTag = "all";

    [ObservableProperty]
    private string _sourceTag = "all";

    [ObservableProperty]
    private string _selectedTag = AllTagsOption;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private bool _allVisibleSelected;

    [ObservableProperty]
    private string _selectionCountText = "";

    [ObservableProperty]
    private string _deliverButtonText = "交给助手整理";

    [ObservableProperty]
    private string _summaryText = "";

    [ObservableProperty]
    private string _errorMessage = "";

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _hasStatusMessage;

    partial void OnStatusMessageChanged(string value)
        => HasStatusMessage = !string.IsNullOrWhiteSpace(value);

    public event Action? TagsRefreshed;

    [ObservableProperty]
    private bool _hasUndo;

    [ObservableProperty]
    private bool _canViewConverted;

    public CapturesViewModel(
        CaptureRepository captures,
        NoteRepository notes,
        TodoRepository todos,
        AttachmentStore attachments,
        AppEventBus events,
        IClipboardService clipboard,
        IDialogService dialogs,
        INavigationService navigation,
        IUiDispatcher dispatcher,
        ILogger<CapturesViewModel>? logger = null)
    {
        _captures = captures;
        _notes = notes;
        _todos = todos;
        _attachments = attachments;
        _events = events;
        _clipboard = clipboard;
        _dialogs = dialogs;
        _navigation = navigation;
        _dispatcher = dispatcher;
        _logger = logger;
        Track(_events.Subscribe<DataChangedEvent>(ev =>
        {
            if (ev.Kind == "captures")
            {
                _dispatcher.TryEnqueue(Refresh);
            }
        }));
    }

    public ObservableCollection<CaptureRowViewModel> Items { get; } = [];
    public ObservableCollection<string> AvailableTags { get; } = [AllTagsOption];

    public void Refresh()
    {
        var allItems = _captures.List(limit: 500);
        RefreshAvailableTags(allItems);

        var query = SearchQuery.Trim();
        var items = query.Length > 0 ? _captures.Search(query, limit: 300) : allItems;

        if (RangeTag == "today")
        {
            var today = DateTime.Today;
            items = items.Where(i => DateTimeOffset.FromUnixTimeMilliseconds(i.CreatedAt).ToLocalTime().Date == today).ToList();
        }
        else if (RangeTag == "week")
        {
            var since = DateTimeOffset.Now.AddDays(-7).ToUnixTimeMilliseconds();
            items = items.Where(i => i.CreatedAt >= since).ToList();
        }

        if (SourceTag != "all")
        {
            items = items.Where(i => string.Equals(i.Source.ToString(), SourceTag, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (!string.IsNullOrWhiteSpace(SelectedTag) && SelectedTag != AllTagsOption)
        {
            items = items.Where(i => AppUtilities.SplitTags(i.Tags).Contains(SelectedTag, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        _selectedIds.IntersectWith(items.Select(i => i.Id));
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(new CaptureRowViewModel(item, _selectedIds.Contains(item.Id), _attachments));
        }

        IsEmpty = Items.Count == 0;
        SummaryText = items.Count == allItems.Count
            ? $"共 {allItems.Count} 条"
            : $"显示 {items.Count} / {allItems.Count} 条";
        UpdateSelectionState();
    }

    public void ToggleSelection(CaptureRowViewModel row, bool selected)
    {
        row.IsSelected = selected;
        if (selected) _selectedIds.Add(row.Id);
        else _selectedIds.Remove(row.Id);
        UpdateSelectionState();
    }

    public void SetAllSelected(bool selected)
    {
        foreach (var row in Items)
        {
            row.IsSelected = selected;
            if (selected) _selectedIds.Add(row.Id);
            else _selectedIds.Remove(row.Id);
        }

        UpdateSelectionState();
    }

    public bool AddCapture(string rawText, string tags)
    {
        var text = rawText.Trim();
        if (text.Length == 0)
        {
            ErrorMessage = "请输入速记内容。";
            return false;
        }

        ErrorMessage = "";
        _captures.Add(text, CaptureSource.Manual, null, AppUtilities.NormalizeTags(tags));
        _events.Publish(new DataChangedEvent("captures"));
        StatusMessage = "已保存速记";
        Refresh();
        return true;
    }

    public async Task<bool> SavePastedImageAsync(string fileName, byte[] bytes, string mediaType, string caption, string tags)
    {
        ErrorMessage = "";
        try
        {
            var saved = await _attachments.SaveLibraryBytesAsync(fileName, bytes, mediaType);
            _captures.Add(
                caption.Trim(),
                CaptureSource.Clipboard,
                saved.StoredPath,
                AppUtilities.NormalizeTags(tags),
                saved.FileName,
                saved.MediaType);
            _events.Publish(new DataChangedEvent("captures"));
            StatusMessage = "已保存粘贴图片";
            Refresh();
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "保存粘贴图片失败。");
            ErrorMessage = $"保存图片失败：{ex.Message}";
            return false;
        }
    }

    public bool UpdateCapture(CaptureRowViewModel row, string rawText, string tags)
    {
        var text = rawText.Trim();
        if (text.Length == 0 && !row.HasAttachment)
        {
            ErrorMessage = "速记内容不能为空。";
            return false;
        }

        ErrorMessage = "";
        var updated = row.Item with
        {
            Text = text,
            Tags = AppUtilities.NormalizeTags(tags),
        };
        _captures.Update(updated);
        _events.Publish(new DataChangedEvent("captures"));
        StatusMessage = "已更新速记";
        Refresh();
        return true;
    }

    public async Task SaveDroppedFilesAsync(IReadOnlyList<(string Name, string Path)> files)
    {
        if (files.Count == 0) return;
        ErrorMessage = "";
        var savedCount = 0;
        var skipped = 0;
        string? lastError = null;
        foreach (var (_, path) in files)
        {
            if (string.IsNullOrWhiteSpace(path) || Directory.Exists(path) || !File.Exists(path))
            {
                skipped++;
                continue;
            }

            try
            {
                var saved = await _attachments.SaveLibraryFileAsync(path);
                _captures.Add("", CaptureSource.Drop, saved.StoredPath, null, saved.FileName, saved.MediaType);
                savedCount++;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "保存拖入文件到受管库失败：{Path}", path);
                lastError = ex.Message;
            }
        }

        if (savedCount > 0)
        {
            _events.Publish(new DataChangedEvent("captures"));
            StatusMessage = skipped > 0
                ? $"已保存 {savedCount} 个文件（跳过 {skipped} 个文件夹或不可用项）"
                : $"已保存 {savedCount} 个文件";
            Refresh();
        }

        if (lastError is not null)
        {
            ErrorMessage = $"部分文件保存失败：{lastError}";
        }
        else if (savedCount == 0 && skipped > 0)
        {
            ErrorMessage = "仅支持拖入文件（不支持文件夹，单个文件上限 50 MB）。";
        }
    }

    public void SaveDroppedText(string rawText)
    {
        var text = rawText.Trim();
        if (text.Length == 0) return;
        ErrorMessage = "";
        _captures.Add(text, CaptureSource.Drop);
        _events.Publish(new DataChangedEvent("captures"));
        StatusMessage = "已保存拖入内容";
        Refresh();
    }

    public void ImportClipboard()
    {
        ErrorMessage = "";
        StatusMessage = "";
        try
        {
            var text = _clipboard.ReadText().Trim();
            if (text.Length == 0)
            {
                ErrorMessage = "剪贴板中没有文本内容。";
                return;
            }

            _captures.Add(text, CaptureSource.Clipboard);
            _events.Publish(new DataChangedEvent("captures"));
            StatusMessage = "已从剪贴板导入";
            Refresh();
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "从剪贴板导入速记失败。");
            ErrorMessage = $"读取剪贴板失败：{ex.Message}";
        }
    }

    public void CopyItem(CaptureRowViewModel row)
    {
        ErrorMessage = "";
        try
        {
            var content = row.HasText ? row.Text : (row.AttachmentPath ?? row.AttachmentName);
            _clipboard.WriteText(content);
            StatusMessage = row.HasText ? "已复制速记内容" : "已复制附件路径";
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "复制速记失败。");
            ErrorMessage = $"复制失败：{ex.Message}";
        }
    }

    public void CopyText(string text, string successMessage)
    {
        ErrorMessage = "";
        try
        {
            _clipboard.WriteText(text);
            StatusMessage = successMessage;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "复制失败。");
            ErrorMessage = $"复制失败：{ex.Message}";
        }
    }

    public void ConvertToTodo(CaptureRowViewModel row)
    {
        ErrorMessage = "";
        var title = BuildTitle(row.Item);
        var details = row.HasText ? row.Text : null;
        var todo = _todos.Add(
            title,
            details,
            null,
            row.Item.Tags,
            null,
            row.Item.AttachmentPath,
            row.Item.AttachmentName,
            row.Item.MediaType);
        _captures.Delete(row.Id);
        _selectedIds.Remove(row.Id);
        SetUndo(new ConvertUndoRecord("todos", [row.Item], [todo.Id]));
        StatusMessage = $"已转为待办：{title}（原速记已移除）";
        _events.Publish(new DataChangedEvent("todos"));
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
    }

    public void ConvertToNote(CaptureRowViewModel row)
    {
        ErrorMessage = "";
        var title = BuildTitle(row.Item);
        var body = BuildNoteBody(row.Item);
        var note = _notes.Add(
            title,
            body,
            row.Item.Tags,
            null,
            row.Item.AttachmentPath,
            row.Item.AttachmentName,
            row.Item.MediaType);
        _captures.Delete(row.Id);
        _selectedIds.Remove(row.Id);
        SetUndo(new ConvertUndoRecord("notes", [row.Item], [note.Id]));
        StatusMessage = $"已转为笔记：{note.Title}（原速记已移除）";
        _events.Publish(new DataChangedEvent("notes"));
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
    }

    public void AskAssistantAnalyze(CaptureRowViewModel row)
    {
        var reference = new MessageReference("capture", row.Id, BuildReferenceTitle(row.Item));
        var prompt = row.HasAttachment
            ? "请读取并分析这条速记及关联附件的核心内容，提炼要点并给出可执行的下一步建议。"
            : "请分析这条速记内容，提炼核心要点并建议是否转为待办或笔记。";
        _navigation.OpenDailyChatWithDraft(prompt, [reference]);
    }

    public void AskAssistantBreakdown(CaptureRowViewModel row)
    {
        var reference = new MessageReference("capture", row.Id, BuildReferenceTitle(row.Item));
        var prompt = row.HasAttachment
            ? "请结合这条速记及附件内容，帮我拆解为可执行的待办事项（建议标题、截止日期与标签），先列给我确认。"
            : "请把这条速记拆解为可执行的待办事项（建议标题、截止日期与标签），先列给我确认。";
        _navigation.OpenDailyChatWithDraft(prompt, [reference]);
    }

    public void AiOrganizeInbox()
    {
        var targets = GetSelectedItems();
        if (targets.Count == 0)
        {
            targets = Items.Select(r => r.Item).Take(MaxChatReferences).ToList();
        }
        else
        {
            targets = targets.Take(MaxChatReferences).ToList();
        }

        if (targets.Count == 0)
        {
            StatusMessage = "";
            ErrorMessage = "当前没有可整理的速记。";
            return;
        }

        var refs = targets.Select(i => new MessageReference("capture", i.Id, BuildReferenceTitle(i))).ToList();
        var prompt = "请帮我整理这些速记，归纳主题并区分哪些适合转为待办、哪些适合合并成笔记、哪些可以清理；涉及写入前请先向我确认。";
        ClearSelection();
        _navigation.OpenDailyChatWithDraft(prompt, refs);
    }

    public async Task DeleteAsync(CaptureRowViewModel row)
    {
        if (!await _dialogs.ConfirmAsync("删除速记", "确定删除这条速记吗？", "删除", "取消", danger: true))
        {
            return;
        }

        _captures.Delete(row.Id);
        _selectedIds.Remove(row.Id);
        _events.Publish(new DataChangedEvent("captures"));
        StatusMessage = "已删除速记";
        Refresh();
    }

    public void DeliverSelected()
    {
        var selected = GetSelectedItems().Take(MaxChatReferences).ToList();
        if (selected.Count == 0) return;
        var refs = selected.Select(i => new MessageReference("capture", i.Id, BuildReferenceTitle(i))).ToList();
        var prompt = "请归纳并总结这些速记的内容（含附件），提炼核心要点和可执行待办。";
        ClearSelection();
        _navigation.OpenDailyChatWithDraft(prompt, refs);
    }

    public void ConvertSelectedToNote()
    {
        var selected = GetSelectedItems();
        if (selected.Count == 0) return;
        var ordered = selected.OrderBy(i => i.CreatedAt).ToList();
        var mergedTags = AppUtilities.NormalizeTags(string.Join(", ", ordered.Select(i => i.Tags).Where(t => !string.IsNullOrWhiteSpace(t))));
        var title = $"速记汇总（{DateTime.Now:MM-dd} · {ordered.Count} 条）";
        var primaryAttach = ordered.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.AttachmentPath));
        var toDelete = ordered
            .Where(i => string.IsNullOrWhiteSpace(i.AttachmentPath) || i.Id == primaryAttach?.Id)
            .ToList();
        var retainedAttachCount = ordered.Count - toDelete.Count;

        var body = string.Join("\n\n---\n\n", ordered.Select(i =>
        {
            var stamp = DateTimeOffset.FromUnixTimeMilliseconds(i.CreatedAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            var sectionBody = BuildNoteBody(i);
            return $"### {AppUtilities.CaptureSourceLabel(i.Source)} · {stamp}\n\n{sectionBody}";
        }));
        var note = _notes.Add(
            title,
            body,
            mergedTags,
            null,
            primaryAttach?.AttachmentPath,
            primaryAttach?.AttachmentName,
            primaryAttach?.MediaType);
        foreach (var item in toDelete)
        {
            _captures.Delete(item.Id);
        }

        SetUndo(new ConvertUndoRecord("notes", toDelete, [note.Id]));
        StatusMessage = retainedAttachCount > 0
            ? $"已合并为笔记：{title}（已保留其余 {retainedAttachCount} 条含附件速记以免断链）"
            : $"已合并为笔记：{title}（原速记已移除）";
        _events.Publish(new DataChangedEvent("notes"));
        _events.Publish(new DataChangedEvent("captures"));
        ClearSelection();
        Refresh();
    }

    public void ConvertSelectedToTodos()
    {
        var selected = GetSelectedItems();
        if (selected.Count == 0) return;
        var createdIds = new List<string>(selected.Count);
        foreach (var item in selected)
        {
            var todo = _todos.Add(
                BuildTitle(item),
                string.IsNullOrWhiteSpace(item.Text) ? null : item.Text,
                null,
                item.Tags,
                null,
                item.AttachmentPath,
                item.AttachmentName,
                item.MediaType);
            createdIds.Add(todo.Id);
            _captures.Delete(item.Id);
        }

        SetUndo(new ConvertUndoRecord("todos", selected, createdIds));
        StatusMessage = $"已批量转为 {selected.Count} 条待办（原速记已移除）";
        _events.Publish(new DataChangedEvent("todos"));
        _events.Publish(new DataChangedEvent("captures"));
        ClearSelection();
        Refresh();
    }

    public void UndoLastConvert()
    {
        if (_lastUndo is not { } undo) return;
        foreach (var id in undo.CreatedIds)
        {
            if (undo.Kind == "todos") _todos.Delete(id);
            else _notes.Delete(id);
        }

        foreach (var capture in undo.DeletedCaptures)
        {
            _captures.Restore(capture);
        }

        SetUndo(null);
        StatusMessage = "已撤销转换，原速记已恢复";
        _events.Publish(new DataChangedEvent(undo.Kind));
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
    }

    public void ViewLastConverted()
    {
        if (_lastUndo is { CreatedIds.Count: > 0 } undo)
        {
            _navigation.OpenDailySection(undo.Kind, undo.CreatedIds[0]);
        }
    }

    public async Task DeleteSelectedAsync()
    {
        var selected = GetSelectedItems();
        if (selected.Count == 0) return;
        if (!await _dialogs.ConfirmAsync("批量删除速记", $"确定删除选中的 {selected.Count} 条速记吗？", "删除", "取消", danger: true))
        {
            return;
        }

        foreach (var item in selected)
        {
            _captures.Delete(item.Id);
            _selectedIds.Remove(item.Id);
        }

        _events.Publish(new DataChangedEvent("captures"));
        StatusMessage = $"已删除 {selected.Count} 条速记";
        Refresh();
    }

    public void ReportError(string message)
    {
        StatusMessage = "";
        ErrorMessage = message;
    }

    public void ClearStatus()
    {
        StatusMessage = "";
        SetUndo(null);
    }

    public void ClearFilters()
    {
        SearchQuery = "";
        RangeTag = "all";
        SourceTag = "all";
        SelectedTag = AllTagsOption;
        Refresh();
    }

    private void SetUndo(ConvertUndoRecord? record)
    {
        _lastUndo = record;
        HasUndo = record is not null && record.DeletedCaptures.Count > 0;
        CanViewConverted = record is not null && record.CreatedIds.Count > 0;
    }

    private List<CaptureItem> GetSelectedItems()
        => _selectedIds.Select(_captures.Get).Where(i => i is not null).Cast<CaptureItem>().ToList();

    private void ClearSelection()
    {
        _selectedIds.Clear();
        foreach (var row in Items)
        {
            row.IsSelected = false;
        }

        UpdateSelectionState();
    }

    private void RefreshAvailableTags(IReadOnlyList<CaptureItem> allItems)
    {
        var tags = allItems
            .SelectMany(i => AppUtilities.SplitTags(i.Tags))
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

    private void UpdateSelectionState()
    {
        HasSelection = _selectedIds.Count > 0;
        AllVisibleSelected = Items.Count > 0 && Items.All(r => r.IsSelected);
        SelectionCountText = HasSelection ? $"已选 {_selectedIds.Count} 项" : "";
        DeliverButtonText = $"交给助手整理 ({_selectedIds.Count})";
    }

    private static string BuildTitle(CaptureItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.Text))
        {
            var firstLine = item.Text.Split('\n', 2)[0].Trim();
            return firstLine.Length > 48 ? firstLine[..48] : firstLine;
        }

        var attachName = !string.IsNullOrWhiteSpace(item.AttachmentName)
            ? item.AttachmentName!
            : (string.IsNullOrWhiteSpace(item.AttachmentPath) ? "" : Path.GetFileName(item.AttachmentPath));
        if (attachName.Length > 0)
        {
            return attachName.Length > 48 ? attachName[..48] : attachName;
        }

        return "未命名速记";
    }

    private static string BuildReferenceTitle(CaptureItem item)
    {
        var title = BuildTitle(item).ReplaceLineEndings(" ").Trim();
        return title.Length > 28 ? title[..28] + "…" : title;
    }

    private static string BuildNoteBody(CaptureItem item)
    {
        var hasText = !string.IsNullOrWhiteSpace(item.Text);
        if (string.IsNullOrWhiteSpace(item.AttachmentPath))
        {
            return item.Text;
        }

        var attachName = !string.IsNullOrWhiteSpace(item.AttachmentName)
            ? item.AttachmentName!
            : Path.GetFileName(item.AttachmentPath);
        return hasText ? $"{item.Text}\n\n> 附件：{attachName}" : $"> 附件：{attachName}";
    }
}
