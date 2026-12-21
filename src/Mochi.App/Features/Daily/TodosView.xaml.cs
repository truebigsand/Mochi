using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Common;
using Windows.System;
using Windows.UI.Text;

namespace Mochi.App.Features.Daily;

public sealed partial class TodosView : UserControl
{
    private readonly AppHost _host;
    private readonly Debouncer _searchDebouncer;
    private readonly bool _ready;

    public TodosView(AppHost host)
    {
        _host = host;
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        ViewModel = new TodosViewModel(host.Todos, host.Events, host.Dialogs, host.Dispatcher);
        InitializeComponent();
        _ready = true;
        Refresh();
    }

    public TodosViewModel ViewModel { get; }

    public void Refresh()
    {
        if (!_ready) return;
        ViewModel.Refresh();
    }

    public void DisposeSubscriptions()
    {
        _searchDebouncer.Dispose();
        ViewModel.Dispose();
    }

    public void SelectItem(string todoId)
    {
        var item = ViewModel.Items.FirstOrDefault(r => r.Id == todoId);
        if (item is not null)
        {
            TodoListView.ScrollIntoView(item);
        }
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not TodoRowViewModel row || args.ItemContainer.ContentTemplateRoot is not Border border)
        {
            return;
        }

        if (border.FindName("TitleText") is TextBlock titleText)
        {
            titleText.Foreground = _host.Theme.Brush(row.IsDone ? "MochiTextMutedBrush" : "MochiTextBrush");
            titleText.TextDecorations = row.IsDone ? TextDecorations.Strikethrough : TextDecorations.None;
        }

        if (border.FindName("DueBadge") is Border dueBadge && border.FindName("DueText") is TextBlock dueText)
        {
            var (bgKey, fgKey) = row.DueKind switch
            {
                "danger" => ("MochiDangerSoftBrush", "MochiDangerBrush"),
                "warning" => ("MochiWarningSoftBrush", "MochiWarningBrush"),
                "info" => ("MochiInfoSoftBrush", "MochiInfoBrush"),
                _ => ("MochiSurfaceAltBrush", "MochiTextMutedBrush"),
            };
            dueBadge.Background = _host.Theme.Brush(bgKey);
            dueText.Foreground = _host.Theme.Brush(fgKey);
        }
    }

    private void AddCurrent()
    {
        if (ViewModel.TryAdd(NewTitleBox.Text, DueDateBox.Text))
        {
            NewTitleBox.Text = "";
            DueDateBox.Text = "";
        }
    }

    private void OnCheckClicked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: TodoRowViewModel row } cb)
        {
            ViewModel.SetStatus(row, cb.IsChecked == true);
        }
    }

    private async void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRowViewModel row })
        {
            await ViewModel.DeleteAsync(row);
        }
    }

    private void OnAddClicked(object sender, RoutedEventArgs e) => AddCurrent();

    private void OnNewTitleKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            AddCurrent();
        }
    }

    private void OnSetTodayClicked(object sender, RoutedEventArgs e) => DueDateBox.Text = DateTime.Today.ToString("yyyy-MM-dd");
    private void OnSetTomorrowClicked(object sender, RoutedEventArgs e) => DueDateBox.Text = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
    private void OnClearDateClicked(object sender, RoutedEventArgs e) => DueDateBox.Text = "";

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        ViewModel.FilterTag = (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "open";
        ViewModel.Refresh();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text;
        _searchDebouncer.Schedule(() =>
        {
            ViewModel.SearchQuery = query;
            ViewModel.Refresh();
        });
    }
}
