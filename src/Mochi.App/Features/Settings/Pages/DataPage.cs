using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Mochi.App.Features.Settings.Pages;

public sealed class DataPage : UserControl, IDisposable
{
    private readonly AppHost _host;
    private readonly DataPageViewModel _vm;
    private readonly TextBlock _statsText;
    private readonly TextBlock _statusText;
    private readonly Button _backupBtn;
    private readonly Button _cleanupBtn;
    private bool _disposed;

    public DataPage(AppHost host, Window ownerWindow)
    {
        _ = ownerWindow;
        _host = host;
        _vm = new DataPageViewModel(
            host.DataRoot,
            host.Database,
            host.Conversations,
            host.Captures,
            host.Notes,
            host.Todos,
            host.Attachments,
            host.Dialogs);
        _vm.PropertyChanged += OnViewModelPropertyChanged;

        var theme = host.Theme;
        _statsText = new TextBlock { Text = _vm.StatsText, FontSize = 13, Foreground = theme.Brush("MochiTextBrush"), LineHeight = 22, TextWrapping = TextWrapping.Wrap };
        _statusText = SettingsUi.MakeStatus(theme);

        _backupBtn = SettingsUi.MakeButton("导出数据库备份", "PrimaryButtonStyle", () => _vm.BackupAsync(), _statusText, theme);
        _cleanupBtn = SettingsUi.MakeButton("清理孤儿附件", "OutlineButtonStyle", () => _vm.CleanupOrphansAsync(), _statusText, theme);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(_backupBtn);
        actions.Children.Add(_cleanupBtn);

        Content = SettingsUi.BuildPage(
            "数据与备份",
            "所有数据保存在本地 SQLite 数据库，备份采用原子临时文件替换。",
            theme,
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    SettingsUi.Field("数据目录", new TextBox { Text = _vm.DataRoot, IsReadOnly = true }, theme),
                    SettingsUi.Field("数据库路径", new TextBox { Text = _vm.DatabasePath, IsReadOnly = true }, theme),
                    _statsText,
                    actions,
                    _statusText,
                },
            }));

        _ = _vm.RefreshStatsAsync();
    }

    public void Dispose()
    {
        _disposed = true;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Dispose();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        _host.Dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (e.PropertyName == nameof(DataPageViewModel.StatsText))
            {
                _statsText.Text = _vm.StatsText;
            }
            else if (e.PropertyName is nameof(DataPageViewModel.StatusMessage) or nameof(DataPageViewModel.StatusIsError))
            {
                SettingsUi.ShowStatus(_statusText, _host.Theme, _vm.StatusMessage, _vm.StatusIsError);
            }
            else if (e.PropertyName == nameof(DataPageViewModel.IsBusy))
            {
                _backupBtn.IsEnabled = !_vm.IsBusy;
                _cleanupBtn.IsEnabled = !_vm.IsBusy;
            }
        });
    }
}
