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
    public string MetaText
    {
        get
        {
            var tagPart = string.IsNullOrWhiteSpace(Item.Tags) ? "" : $" · #{Item.Tags}";
            return $"{AppUtilities.CaptureSourceLabel(Item.Source)} · {AppUtilities.FormatRelativeTime(Item.CreatedAt)}{tagPart}";
        }
    }

    [ObservableProperty]
    private bool _isSelected = isSelected;
}

public sealed partial class CapturesViewModel : ViewModelBase
{
    private readonly CaptureRepository _captures;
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
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _canDeliver;

    [ObservableProperty]
    private string _deliverButtonText = "汇总到对话";

    [ObservableProperty]
    private string _errorMessage = "";

    [ObservableProperty]
    private string _statusMessage = "";

    public CapturesViewModel(
        CaptureRepository captures,
        TodoRepository todos,
        AppEventBus events,
        IClipboardService clipboard,
        IDialogService dialogs,
        INavigationService navigation,
        IUiDispatcher dispatcher,
        ILogger<CapturesViewModel>? logger = null)
    {
        _captures = captures;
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

    public void Refresh()
    {
        var query = SearchQuery.Trim();
        var items = query.Length > 0 ? _captures.Search(query) : _captures.List();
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

        _selectedIds.IntersectWith(items.Select(i => i.Id));
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(new CaptureRowViewModel(item, _selectedIds.Contains(item.Id)));
        }

        IsEmpty = Items.Count == 0;
        UpdateDeliverState();
    }

    public void ToggleSelection(CaptureRowViewModel row, bool selected)
    {
        row.IsSelected = selected;
        if (selected) _selectedIds.Add(row.Id);
        else _selectedIds.Remove(row.Id);
        UpdateDeliverState();
    }

    public bool AddCapture(string rawText, string tags)
    {
        var text = rawText.Trim();
        if (text.Length == 0) return false;
        ErrorMessage = "";
        StatusMessage = "";
        _captures.Add(text, CaptureSource.Manual, null, tags);
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
        return true;
    }

    public void ImportClipboard()
    {
        ErrorMessage = "";
        StatusMessage = "";
        try
        {
            var text = _clipboard.ReadText().Trim();
            if (text.Length == 0) return;
            _captures.Add(text, CaptureSource.Clipboard);
            _events.Publish(new DataChangedEvent("captures"));
            Refresh();
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "从剪贴板导入速记失败。");
            ErrorMessage = $"读取剪贴板失败：{ex.Message}";
        }
    }

    public void ConvertToTodo(CaptureRowViewModel row)
    {
        ErrorMessage = "";
        var firstLine = row.Text.Split('\n', 2)[0].Trim();
        var title = firstLine.Length > 48 ? firstLine[..48] : firstLine;
        _todos.Add(title, row.Text);
        _events.Publish(new DataChangedEvent("todos"));
        StatusMessage = $"已转为待办：{title}";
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
        Refresh();
    }

    public void DeliverSelected()
    {
        var selected = _selectedIds
            .Select(_captures.Get)
            .Where(item => item is not null)
            .Select((item, idx) => $"{idx + 1}. {item!.Text}")
            .ToList();
        if (selected.Count == 0) return;
        var prompt = "请帮我归纳并总结以下速记内容，提炼核心要点和可执行的待办：\n\n" + string.Join("\n\n", selected);
        _selectedIds.Clear();
        foreach (var row in Items)
        {
            row.IsSelected = false;
        }

        UpdateDeliverState();
        _navigation.OpenDailyChatWithDraft(prompt);
    }

    private void UpdateDeliverState()
    {
        CanDeliver = _selectedIds.Count > 0;
        DeliverButtonText = $"汇总到对话 ({_selectedIds.Count})";
    }
}
