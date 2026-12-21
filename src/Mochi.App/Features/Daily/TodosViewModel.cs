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

public sealed class TodoRowViewModel(TodoItemRecord item)
{
    public TodoItemRecord Item { get; } = item;
    public string Id => Item.Id;
    public string Title => Item.Title;
    public string Details => Item.Details ?? "";
    public bool HasDetails => !string.IsNullOrWhiteSpace(Item.Details);
    public bool IsDone => Item.Status == TodoStatuses.Done;
    public bool HasDue => Item.DueAt is not null;
    public bool HasAttachment => !string.IsNullOrWhiteSpace(Item.AttachmentPath);
    public string? AttachmentPath => Item.AttachmentPath;
    public string AttachmentName => !string.IsNullOrWhiteSpace(Item.AttachmentName)
        ? Item.AttachmentName!
        : (HasAttachment ? Path.GetFileName(Item.AttachmentPath!) : "");
    public string? MediaType => Item.MediaType;
    public IReadOnlyList<string> TagList { get; } = AppUtilities.SplitTags(item.Tags);
    public bool HasTags => TagList.Count > 0;
    public bool HasCompletedAt => IsDone && Item.CompletedAt is not null;
    public string CompletedLabel => Item.CompletedAt is { } ms
        ? $"完成于 {AppUtilities.FormatRelativeTime(ms)}"
        : "";

    public string DueLabel
    {
        get
        {
            if (Item.DueAt is not { } dueMs) return "";
            var dueDate = DateTimeOffset.FromUnixTimeMilliseconds(dueMs).ToLocalTime().Date;
            var overdue = !IsDone && dueDate < DateTime.Today;
            var isToday = !IsDone && dueDate == DateTime.Today;
            var isTomorrow = !IsDone && dueDate == DateTime.Today.AddDays(1);
            return overdue
                ? $"逾期 {dueDate:MM-dd}"
                : isToday
                    ? "今天截止"
                    : isTomorrow
                        ? "明天截止"
                        : dueDate.ToString("yyyy-MM-dd");
        }
    }

    public string DueKind
    {
        get
        {
            if (Item.DueAt is not { } dueMs || IsDone) return "muted";
            var dueDate = DateTimeOffset.FromUnixTimeMilliseconds(dueMs).ToLocalTime().Date;
            if (dueDate < DateTime.Today) return "danger";
            return dueDate == DateTime.Today ? "warning" : "info";
        }
    }
}

public sealed partial class TodosViewModel : ViewModelBase
{
    public const string AllTagsOption = "全部标签";

    private readonly TodoRepository _todos;
    private readonly NoteRepository _notes;
    private readonly AppEventBus _events;
    private readonly IClipboardService _clipboard;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<TodosViewModel>? _logger;
    private (string Id, string PreviousStatus)? _lastToggle;

    [ObservableProperty]
    private string _filterTag = "open";

    [ObservableProperty]
    private string _selectedTag = AllTagsOption;

    [ObservableProperty]
    private string _sortMode = "due";

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _validationText = "";

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private string _parsePreviewText = "";

    [ObservableProperty]
    private bool _hasParsePreview;

    [ObservableProperty]
    private bool _canUndoToggle;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _hasCompleted;

    [ObservableProperty]
    private string _openCountText = "未完成 0";

    [ObservableProperty]
    private string _overdueCountText = "逾期 0";

    [ObservableProperty]
    private string _todayCountText = "今日 0";

    [ObservableProperty]
    private string _doneCountText = "已完成 0";

    [ObservableProperty]
    private bool _hasOverdue;

    [ObservableProperty]
    private bool _hasToday;

    public TodosViewModel(
        TodoRepository todos,
        NoteRepository notes,
        AppEventBus events,
        IClipboardService clipboard,
        IDialogService dialogs,
        INavigationService navigation,
        IUiDispatcher dispatcher,
        ILogger<TodosViewModel>? logger = null)
    {
        _todos = todos;
        _notes = notes;
        _events = events;
        _clipboard = clipboard;
        _dialogs = dialogs;
        _navigation = navigation;
        _dispatcher = dispatcher;
        _logger = logger;
        Track(_events.Subscribe<DataChangedEvent>(ev =>
        {
            if (ev.Kind == "todos")
            {
                _dispatcher.TryEnqueue(Refresh);
            }
        }));
    }

    public event Action? TagsRefreshed;

    public ObservableCollection<TodoRowViewModel> Items { get; } = [];
    public ObservableCollection<string> AvailableTags { get; } = [AllTagsOption];

    public void Refresh()
    {
        var allItems = _todos.List(limit: 500);
        RefreshAvailableTags(allItems);
        UpdateCounts(allItems);

        var query = SearchQuery.Trim();
        var items = query.Length > 0 ? _todos.Search(query, limit: 300) : allItems;

        var today = DateTime.Today;
        var nextWeekEnd = today.AddDays(7);
        items = FilterTag switch
        {
            "open" => items.Where(i => i.Status == TodoStatuses.Open).ToList(),
            "done" => items.Where(i => i.Status == TodoStatuses.Done).ToList(),
            "today" => items.Where(i => i.Status == TodoStatuses.Open && GetLocalDate(i.DueAt) == today).ToList(),
            "overdue" => items.Where(i => i.Status == TodoStatuses.Open && GetLocalDate(i.DueAt) is { } d && d < today).ToList(),
            "week" => items.Where(i => i.Status == TodoStatuses.Open && GetLocalDate(i.DueAt) is { } d && d >= today && d <= nextWeekEnd).ToList(),
            _ => items,
        };

        if (!string.IsNullOrWhiteSpace(SelectedTag) && SelectedTag != AllTagsOption)
        {
            items = items.Where(i => AppUtilities.SplitTags(i.Tags).Contains(SelectedTag, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        items = SortItems(items);

        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(new TodoRowViewModel(item));
        }

        IsEmpty = Items.Count == 0;
    }

    public void UpdateParsePreview(string rawTitle)
    {
        var parsed = TodoQuickParser.Parse(rawTitle);
        if (!parsed.HasHints)
        {
            ParsePreviewText = "";
            HasParsePreview = false;
            return;
        }

        var parts = new List<string>();
        if (parsed.DueDate is { } d) parts.Add($"截止 {d:yyyy-MM-dd}");
        if (parsed.Tags.Count > 0) parts.Add("标签 " + string.Join(" ", parsed.Tags.Select(t => $"#{t}")));
        ParsePreviewText = "已识别：" + string.Join(" · ", parts);
        HasParsePreview = true;
    }

    public bool TryAdd(string rawTitle, DateTimeOffset? pickedDue, string rawTags = "", string rawDetails = "")
    {
        ValidationText = "";
        var trimmed = rawTitle.Trim();
        if (trimmed.Length == 0)
        {
            ValidationText = "请输入待办标题。";
            return false;
        }

        var parsed = TodoQuickParser.Parse(trimmed);
        var title = parsed.Title;
        var mergedTags = AppUtilities.NormalizeTags(string.Join(", ", AppUtilities.SplitTags(rawTags).Concat(parsed.Tags)));
        var effectiveDue = pickedDue is { } p
            ? SqliteUtil.EndOfLocalDayMs(p.LocalDateTime.Date)
            : (parsed.DueDate is { } d ? SqliteUtil.EndOfLocalDayMs(d) : (long?)null);

        _todos.Add(title, rawDetails, effectiveDue, mergedTags);
        CanUndoToggle = false;
        _lastToggle = null;
        ParsePreviewText = "";
        HasParsePreview = false;
        StatusMessage = $"已添加：{title}";
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
        return true;
    }

    public bool TryUpdate(TodoItemRecord original, string rawTitle, string rawDetails, DateTimeOffset? dueDate, string rawTags, bool isDone)
    {
        ValidationText = "";
        var title = rawTitle.Trim();
        if (title.Length == 0)
        {
            ValidationText = "待办标题不能为空。";
            return false;
        }

        long? dueAt = dueDate is { } d ? SqliteUtil.EndOfLocalDayMs(d.LocalDateTime.Date) : null;
        var nextStatus = isDone ? TodoStatuses.Done : TodoStatuses.Open;
        var updated = original with
        {
            Title = title,
            Details = SqliteUtil.NormalizeOptional(rawDetails),
            DueAt = dueAt,
            Tags = AppUtilities.NormalizeTags(rawTags),
            Status = nextStatus,
            CompletedAt = nextStatus == TodoStatuses.Done ? original.CompletedAt ?? SqliteUtil.NowMs() : null,
        };
        _todos.Update(updated);
        CanUndoToggle = false;
        _lastToggle = null;
        StatusMessage = $"已更新：{title}";
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
        return true;
    }

    public void SetDueDate(TodoRowViewModel row, DateTime? localDay)
    {
        var updated = row.Item with
        {
            DueAt = localDay is { } d ? SqliteUtil.EndOfLocalDayMs(d.Date) : null,
        };
        _todos.Update(updated);
        CanUndoToggle = false;
        _lastToggle = null;
        StatusMessage = localDay is { } day ? $"已调整截止日期：{day:yyyy-MM-dd}" : "已清除截止日期";
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
    }

    public void SetStatus(TodoRowViewModel row, bool done)
    {
        var previous = row.Item.Status;
        var next = done ? TodoStatuses.Done : TodoStatuses.Open;
        _todos.SetStatus(row.Id, next);
        _lastToggle = (row.Id, previous);
        CanUndoToggle = true;
        StatusMessage = done ? $"已完成：{row.Title}" : $"已重新打开：{row.Title}";
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
    }

    public void UndoLastToggle()
    {
        if (_lastToggle is not { } last) return;
        _lastToggle = null;
        CanUndoToggle = false;
        if (_todos.Get(last.Id) is not null)
        {
            _todos.SetStatus(last.Id, last.PreviousStatus);
            StatusMessage = "已撤销状态变更";
            _events.Publish(new DataChangedEvent("todos"));
            Refresh();
        }
    }

    public void CopyItem(TodoRowViewModel row)
    {
        try
        {
            var lines = new List<string> { row.Title };
            if (row.HasDue) lines.Add($"截止：{row.DueLabel}");
            if (row.HasTags) lines.Add($"标签：{string.Join(", ", row.TagList)}");
            if (row.HasDetails) lines.Add(row.Details);
            _clipboard.WriteText(string.Join("\n", lines));
            StatusMessage = "已复制待办内容";
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "复制待办失败。");
            ValidationText = $"复制失败：{ex.Message}";
        }
    }

    public void ConvertToNote(TodoRowViewModel row)
    {
        var parts = new List<string>();
        if (row.HasDue) parts.Add($"- 截止日期：{row.DueLabel}");
        parts.Add($"- 状态：{(row.IsDone ? "已完成" : "未完成")}");
        if (row.HasDetails) parts.Add("\n" + row.Details);
        var note = _notes.Add(
            row.Title,
            string.Join("\n", parts),
            row.Item.Tags,
            null,
            row.Item.AttachmentPath,
            row.Item.AttachmentName,
            row.Item.MediaType);
        _events.Publish(new DataChangedEvent("notes"));
        StatusMessage = $"已转为笔记：{note.Title}";
    }

    public void AskAssistantPlan()
    {
        var prompt = "请使用应用内工具查看当前未完成与逾期待办（可结合近期速记），帮我梳理今天的优先级、逾期项处置建议和可以合并的事项；如需批量调整请先用卡片向我确认。";
        _navigation.OpenDailyChatWithDraft(prompt);
    }

    public void AskAssistantBreakdown(TodoRowViewModel row)
    {
        var reference = new MessageReference("todo", row.Id, row.Title);
        _navigation.OpenDailyChatWithDraft("请把这条待办拆解为可执行的具体步骤，并结合内容帮我判断要不要写入备注或拆成多条子待办。", [reference]);
    }

    public void AskAssistantExecute(TodoRowViewModel row)
    {
        var reference = new MessageReference("todo", row.Id, row.Title);
        var text = row.HasAttachment ? "请读取这条待办关联的附件与备注，并帮我推进完成。" : "请帮我推进完成这条待办。";
        _navigation.OpenDailyChatWithDraft(text, [reference]);
    }

    public async Task DeleteAsync(TodoRowViewModel row)
    {
        if (!await _dialogs.ConfirmAsync("删除待办", $"确定删除「{row.Title}」吗？", "删除", "取消", danger: true))
        {
            return;
        }

        _todos.Delete(row.Id);
        if (_lastToggle?.Id == row.Id)
        {
            _lastToggle = null;
            CanUndoToggle = false;
        }

        StatusMessage = "已删除待办";
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
    }

    public async Task ClearCompletedAsync()
    {
        var doneItems = _todos.List(TodoStatuses.Done, limit: 1000);
        if (doneItems.Count == 0) return;
        if (!await _dialogs.ConfirmAsync("清理已完成待办", $"确定删除全部 {doneItems.Count} 条已完成待办吗？", "清理", "取消", danger: true))
        {
            return;
        }

        foreach (var item in doneItems)
        {
            _todos.Delete(item.Id);
        }

        _lastToggle = null;
        CanUndoToggle = false;
        StatusMessage = $"已清理 {doneItems.Count} 条已完成待办";
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
    }

    public void ReportError(string message)
    {
        StatusMessage = "";
        ValidationText = message;
    }

    public void ClearFilters()
    {
        SearchQuery = "";
        FilterTag = "open";
        SelectedTag = AllTagsOption;
        SortMode = "due";
        Refresh();
    }

    private List<TodoItemRecord> SortItems(List<TodoItemRecord> items) => SortMode switch
    {
        "created" => items
            .OrderBy(i => i.Status == TodoStatuses.Open ? 0 : 1)
            .ThenByDescending(i => i.CreatedAt)
            .ToList(),
        "title" => items
            .OrderBy(i => i.Status == TodoStatuses.Open ? 0 : 1)
            .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList(),
        _ => items
            .OrderBy(i => i.Status == TodoStatuses.Open ? 0 : 1)
            .ThenBy(i => i.DueAt is null ? 1 : 0)
            .ThenBy(i => i.DueAt ?? long.MaxValue)
            .ThenByDescending(i => i.CreatedAt)
            .ToList(),
    };

    private void UpdateCounts(IReadOnlyList<TodoItemRecord> allItems)
    {
        var today = DateTime.Today;
        var openCount = allItems.Count(i => i.Status == TodoStatuses.Open);
        var doneCount = allItems.Count(i => i.Status == TodoStatuses.Done);
        var overdueCount = allItems.Count(i => i.Status == TodoStatuses.Open && GetLocalDate(i.DueAt) is { } d && d < today);
        var todayCount = allItems.Count(i => i.Status == TodoStatuses.Open && GetLocalDate(i.DueAt) == today);

        OpenCountText = $"未完成 {openCount}";
        OverdueCountText = $"逾期 {overdueCount}";
        TodayCountText = $"今日 {todayCount}";
        DoneCountText = $"已完成 {doneCount}";
        HasOverdue = overdueCount > 0;
        HasToday = todayCount > 0;
        HasCompleted = doneCount > 0;
    }

    private void RefreshAvailableTags(IReadOnlyList<TodoItemRecord> allItems)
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

    private static DateTime? GetLocalDate(long? unixMs)
        => unixMs is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().Date : null;
}
