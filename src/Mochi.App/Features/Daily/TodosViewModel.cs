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

public sealed partial class TodosViewModel : ViewModelBase
{
    private readonly TodoRepository _todos;
    private readonly AppEventBus _events;
    private readonly IDialogService _dialogs;
    private readonly IUiDispatcher _dispatcher;

    [ObservableProperty]
    private string _filterTag = "open";

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string _validationText = "";

    [ObservableProperty]
    private bool _isEmpty = true;

    public TodosViewModel(
        TodoRepository todos,
        AppEventBus events,
        IDialogService dialogs,
        IUiDispatcher dispatcher)
    {
        _todos = todos;
        _events = events;
        _dialogs = dialogs;
        _dispatcher = dispatcher;
        Track(_events.Subscribe<DataChangedEvent>(ev =>
        {
            if (ev.Kind == "todos")
            {
                _dispatcher.TryEnqueue(Refresh);
            }
        }));
    }

    public ObservableCollection<TodoRowViewModel> Items { get; } = [];

    public void Refresh()
    {
        var query = SearchQuery.Trim();
        var items = query.Length > 0 ? _todos.Search(query) : _todos.List(FilterTag == "all" ? null : FilterTag);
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

        _todos.Add(title, null, dueAt);
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
        return true;
    }

    public void SetStatus(TodoRowViewModel row, bool done)
    {
        _todos.SetStatus(row.Id, done ? TodoStatuses.Done : TodoStatuses.Open);
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
    }

    public async Task DeleteAsync(TodoRowViewModel row)
    {
        if (!await _dialogs.ConfirmAsync("删除待办", $"确定删除「{row.Title}」吗？", "删除", "取消", danger: true))
        {
            return;
        }

        _todos.Delete(row.Id);
        _events.Publish(new DataChangedEvent("todos"));
        Refresh();
    }
}
