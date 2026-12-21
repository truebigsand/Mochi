using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;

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

    public string DueLabel
    {
        get
        {
            if (Item.DueAt is not { } dueMs) return "";
            var dueDate = DateTimeOffset.FromUnixTimeMilliseconds(dueMs).ToLocalTime().Date;
            var overdue = !IsDone && dueDate < DateTime.Today;
            var isToday = !IsDone && dueDate == DateTime.Today;
            return overdue ? $"逾期 {dueDate:MM-dd}" : isToday ? "今天截止" : dueDate.ToString("yyyy-MM-dd");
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

public sealed partial class TodosViewModel(
    TodoRepository todos,
    AppEventBus events,
    IDialogService dialogs) : ViewModelBase
{
    [ObservableProperty]
    private string _filterTag = "open";

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _validationText = "";

    [ObservableProperty]
    private bool _isEmpty = true;

    public ObservableCollection<TodoRowViewModel> Items { get; } = [];

    public void Refresh()
    {
        var query = SearchQuery.Trim();
        var items = query.Length > 0 ? todos.Search(query) : todos.List(FilterTag == "all" ? null : FilterTag);
        if (query.Length > 0 && FilterTag != "all")
        {
            items = items.Where(i => i.Status == FilterTag).ToList();
        }

        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(new TodoRowViewModel(item));
        }

        IsEmpty = Items.Count == 0;
    }

    public bool TryAdd(string rawTitle, string rawDue)
    {
        ValidationText = "";
        var title = rawTitle.Trim();
        if (title.Length == 0)
        {
            ValidationText = "请输入待办标题。";
            return false;
        }

        long? dueAt = null;
        var dueRaw = rawDue.Trim();
        if (dueRaw.Length > 0)
        {
            if (!SqliteUtil.TryParseLocalDay(dueRaw, out var parsed))
            {
                ValidationText = "日期格式需为 yyyy-MM-dd。";
                return false;
            }

            dueAt = SqliteUtil.EndOfLocalDayMs(parsed);
        }

        todos.Add(title, null, dueAt);
        events.Publish(new DataChangedEvent("todos"));
        Refresh();
        return true;
    }

    public void SetStatus(TodoRowViewModel row, bool done)
    {
        todos.SetStatus(row.Id, done ? TodoStatuses.Done : TodoStatuses.Open);
        events.Publish(new DataChangedEvent("todos"));
        Refresh();
    }

    public async Task DeleteAsync(TodoRowViewModel row)
    {
        if (!await dialogs.ConfirmAsync("删除待办", $"确定删除「{row.Title}」吗？", "删除", "取消", danger: true))
        {
            return;
        }

        todos.Delete(row.Id);
        events.Publish(new DataChangedEvent("todos"));
        Refresh();
    }
}
