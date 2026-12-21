using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Common;

namespace Mochi.App.Features.Daily;

public sealed partial class CapturesView : UserControl
{
    private readonly Debouncer _searchDebouncer;
    private readonly bool _ready;

    public CapturesView(AppHost host)
    {
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        ViewModel = new CapturesViewModel(
            host.Captures,
            host.Todos,
            host.Events,
            host.Clipboard,
            host.Dialogs,
            host.Navigation,
            host.Dispatcher,
            host.Services.GetService<ILogger<CapturesViewModel>>());
        InitializeComponent();
        _ready = true;
        Refresh();
    }

    public CapturesViewModel ViewModel { get; }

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

    public void SelectItem(string captureId)
    {
        var item = ViewModel.Items.FirstOrDefault(r => r.Id == captureId);
        if (item is not null)
        {
            CaptureListView.ScrollIntoView(item);
        }
    }

    private void OnAddCaptureClicked(object sender, RoutedEventArgs e)
    {
        if (ViewModel.AddCapture(NewCaptureBox.Text, TagsBox.Text))
        {
            NewCaptureBox.Text = "";
            TagsBox.Text = "";
        }
    }

    private void OnImportClipboardClicked(object sender, RoutedEventArgs e) => ViewModel.ImportClipboard();
    private void OnDeliverSelectedClicked(object sender, RoutedEventArgs e) => ViewModel.DeliverSelected();

    private void OnItemCheckClicked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: CaptureRowViewModel row } cb)
        {
            ViewModel.ToggleSelection(row, cb.IsChecked == true);
        }
    }

    private void OnToTodoClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            ViewModel.ConvertToTodo(row);
        }
    }

    private async void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            await ViewModel.DeleteAsync(row);
        }
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        ViewModel.RangeTag = (RangeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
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
