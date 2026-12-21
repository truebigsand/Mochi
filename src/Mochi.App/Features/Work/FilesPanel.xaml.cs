using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Common;

namespace Mochi.App.Features.Work;

public sealed partial class FilesPanel : UserControl
{
    private readonly Debouncer _filterDebouncer;

    public FilesPanel(AppHost host)
    {
        _filterDebouncer = new Debouncer(180, host.Dispatcher);
        ViewModel = new FilesPanelViewModel(host.Dispatcher, host.Services.GetService<ILogger<FilesPanelViewModel>>());
        InitializeComponent();
        Unloaded += (_, _) =>
        {
            _filterDebouncer.Cancel();
            ViewModel.CancelPending();
        };
    }

    public FilesPanelViewModel ViewModel { get; }

    public void SetRoot(string rootPath) => ViewModel.SetRoot(rootPath);

    public void DisposeSubscriptions()
    {
        _filterDebouncer.Dispose();
        ViewModel.Dispose();
    }

    private void OnFileItemClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is string rel)
        {
            ViewModel.PreviewFile(rel);
        }
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        var query = FilterBox.Text;
        _filterDebouncer.Schedule(() =>
        {
            ViewModel.FilterQuery = query;
            ViewModel.ApplyFilter();
        });
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e) => ViewModel.StartScan();
    private void OnClosePreviewClicked(object sender, RoutedEventArgs e) => ViewModel.ClosePreview();
}
