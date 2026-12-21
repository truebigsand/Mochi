using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.App.Features.Daily;

public sealed partial class CaptureRowViewModel(CaptureItem item, bool isSelected) : ObservableObject
{
    public CaptureItem Item { get; } = item;
    public string Id => Item.Id;
    public string Text => Item.Text;
    public string? AttachmentPath => Item.AttachmentPath;
    public bool HasAttachment => !string.IsNullOrWhiteSpace(Item.AttachmentPath);
    public string AttachmentName => HasAttachment ? Path.GetFileName(Item.AttachmentPath!) : "";
    public IReadOnlyList<string> TagList { get; } = AppUtilities.SplitTags(item.Tags);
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
    private bool _isSelected = isSelected;
}

public sealed partial class CapturesViewModel : ViewModelBase
{
    public const string AllTagsOption = "全部标签";

    private readonly CaptureRepository _captures;
    private readonly NoteRepository _notes;
    private readonly TodoRepository _todos;
    private readonly AppEventBus _events;
    private readonly IClipboardService _clipboard;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<CapturesViewModel>? _logger;
    private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);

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
    private string _deliverButtonText = "汇总到对话";

    [ObservableProperty]
    private string _summaryText = "";

    [ObservableProperty]
    private string _errorMessage = "";

    [ObservableProperty]
    private string _statusMessage = "";

    public CapturesViewModel(
        CaptureRepository captures,
        NoteRepository notes,
        TodoRepository todos,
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
            Items.Add(new CaptureRowViewModel(item, _selectedIds.Contains(item.Id)));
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

    public bool UpdateCapture(CaptureRowViewModel row, string rawText, string tags)
    {
        var text = rawText.Trim();
        if (text.Length == 0)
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

    public void SaveDroppedFiles(IReadOnlyList<(string Name, string Path)> files)
    {
        if (files.Count == 0) return;
        ErrorMessage = "";
        foreach (var (name, path) in files)
        {
            _captures.Add($"拖入文件：{name}", CaptureSource.Drop, path);
        }

        _events.Publish(new DataChangedEvent("captures"));
        StatusMessage = $"已保存 {files.Count} 个文件";
        Refresh();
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
            _clipboard.WriteText(row.Text);
            StatusMessage = "已复制速记内容";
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
        var title = BuildTitle(row.Text);
        _todos.Add(title, row.Text, null, row.Item.Tags);
        _events.Publish(new DataChangedEvent("todos"));
        StatusMessage = $"已转为待办：{title}";
    }

    public void ConvertToNote(CaptureRowViewModel row)
    {
        ErrorMessage = "";
        var title = BuildTitle(row.Text);
        var body = row.HasAttachment
            ? $"{row.Text}\n\n> 附件路径：`{row.AttachmentPath}`"
            : row.Text;
        var note = _notes.Add(title, body, row.Item.Tags);
        _events.Publish(new DataChangedEvent("notes"));
        StatusMessage = $"已转为笔记：{note.Title}";
    }

    public void SendToChat(CaptureRowViewModel row)
    {
        _navigation.OpenDailyChatWithDraft(row.Text);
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
        var selected = GetSelectedItems();
        if (selected.Count == 0) return;
        var prompt = "请帮我归纳并总结以下速记内容，提炼核心要点和可执行的待办：\n\n"
            + string.Join("\n\n", selected.Select((item, idx) => $"{idx + 1}. {item.Text}"));
        ClearSelection();
        _navigation.OpenDailyChatWithDraft(prompt);
    }

    public void ConvertSelectedToNote()
    {
        var selected = GetSelectedItems();
        if (selected.Count == 0) return;
        var ordered = selected.OrderBy(i => i.CreatedAt).ToList();
        var mergedTags = AppUtilities.NormalizeTags(string.Join(", ", ordered.Select(i => i.Tags).Where(t => !string.IsNullOrWhiteSpace(t))));
        var title = $"速记汇总（{DateTime.Now:MM-dd} · {ordered.Count} 条）";
        var body = string.Join("\n\n---\n\n", ordered.Select(i =>
        {
            var stamp = DateTimeOffset.FromUnixTimeMilliseconds(i.CreatedAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            var attach = string.IsNullOrWhiteSpace(i.AttachmentPath) ? "" : $"\n\n> 附件：`{i.AttachmentPath}`";
            return $"### {AppUtilities.CaptureSourceLabel(i.Source)} · {stamp}\n\n{i.Text}{attach}";
        }));
        _notes.Add(title, body, mergedTags);
        _events.Publish(new DataChangedEvent("notes"));
        ClearSelection();
        StatusMessage = $"已合并为笔记：{title}";
    }

    public void ConvertSelectedToTodos()
    {
        var selected = GetSelectedItems();
        if (selected.Count == 0) return;
        foreach (var item in selected)
        {
            _todos.Add(BuildTitle(item.Text), item.Text, null, item.Tags);
        }

        _events.Publish(new DataChangedEvent("todos"));
        ClearSelection();
        StatusMessage = $"已批量转为 {selected.Count} 条待办";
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

    public void ClearFilters()
    {
        SearchQuery = "";
        RangeTag = "all";
        SourceTag = "all";
        SelectedTag = AllTagsOption;
        Refresh();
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
    }

    private void UpdateSelectionState()
    {
        HasSelection = _selectedIds.Count > 0;
        AllVisibleSelected = Items.Count > 0 && Items.All(r => r.IsSelected);
        SelectionCountText = HasSelection ? $"已选 {_selectedIds.Count} 项" : "";
        DeliverButtonText = $"汇总到对话 ({_selectedIds.Count})";
    }

    private static string BuildTitle(string text)
    {
        var firstLine = text.Split('\n', 2)[0].Trim();
        return firstLine.Length > 48 ? firstLine[..48] : firstLine;
    }
}
