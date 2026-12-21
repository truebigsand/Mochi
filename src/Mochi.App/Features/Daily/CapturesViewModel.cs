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

public sealed partial class CapturesViewModel(
    CaptureRepository captures,
    TodoRepository todos,
    AppEventBus events,
    IClipboardService clipboard,
    IDialogService dialogs,
    INavigationService navigation,
    ILogger<CapturesViewModel>? logger = null) : ViewModelBase
{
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

    public ObservableCollection<CaptureRowViewModel> Items { get; } = [];

    public void Refresh()
    {
        var query = SearchQuery.Trim();
        var items = query.Length > 0 ? captures.Search(query) : captures.List();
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
        captures.Add(text, CaptureSource.Manual, null, tags);
        events.Publish(new DataChangedEvent("captures"));
        Refresh();
        return true;
    }

    public void ImportClipboard()
    {
        ErrorMessage = "";
        try
        {
            var text = clipboard.ReadText().Trim();
            if (text.Length == 0) return;
            captures.Add(text, CaptureSource.Clipboard);
            events.Publish(new DataChangedEvent("captures"));
            Refresh();
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "从剪贴板导入速记失败。");
            ErrorMessage = $"读取剪贴板失败：{ex.Message}";
        }
    }

    public void ConvertToTodo(CaptureRowViewModel row)
    {
        var firstLine = row.Text.Split('\n', 2)[0].Trim();
        todos.Add(firstLine.Length > 48 ? firstLine[..48] : firstLine, row.Text);
        events.Publish(new DataChangedEvent("todos"));
    }

    public async Task DeleteAsync(CaptureRowViewModel row)
    {
        if (!await dialogs.ConfirmAsync("删除速记", "确定删除这条速记吗？", "删除", "取消", danger: true))
        {
            return;
        }

        captures.Delete(row.Id);
        _selectedIds.Remove(row.Id);
        events.Publish(new DataChangedEvent("captures"));
        Refresh();
    }

    public void DeliverSelected()
    {
        var selected = _selectedIds
            .Select(captures.Get)
            .Where(item => item is not null)
            .Select((item, idx) => $"{idx + 1}. {item!.Text}")
            .ToList();
        if (selected.Count == 0) return;
        var prompt = "请帮我归纳并总结以下速记内容，提炼核心要点和可执行的待办：\n\n" + string.Join("\n\n", selected);
        _selectedIds.Clear();
        UpdateDeliverState();
        navigation.OpenDailyChatWithDraft(prompt);
    }

    private void UpdateDeliverState()
    {
        CanDeliver = _selectedIds.Count > 0;
        DeliverButtonText = $"汇总到对话 ({_selectedIds.Count})";
    }
}
