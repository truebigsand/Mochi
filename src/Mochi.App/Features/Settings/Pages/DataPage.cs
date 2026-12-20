using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Settings.Pages;

public sealed class DataPage : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly TextBlock _statsText;
    private readonly TextBlock _statusText;

    public DataPage(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        var theme = host.Theme;
        _statsText = new TextBlock { FontSize = 13, Foreground = theme.Brush("MochiTextBrush"), LineHeight = 22, TextWrapping = TextWrapping.Wrap };
        _statusText = SettingsUi.MakeStatus(theme);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(SettingsUi.MakeButton("导出数据库备份", "PrimaryButtonStyle", async () => await BackupAsync()));
        actions.Children.Add(SettingsUi.MakeButton("清理孤儿附件", "OutlineButtonStyle", CleanupOrphans));

        Content = SettingsUi.BuildPage(
            "数据与备份",
            "所有数据保存在本地 SQLite 数据库，备份采用原子临时文件替换。",
            theme,
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    SettingsUi.Field("数据目录", new TextBox { Text = host.DataRoot, IsReadOnly = true }, theme),
                    SettingsUi.Field("数据库路径", new TextBox { Text = AppPaths.DatabasePath(host.DataRoot), IsReadOnly = true }, theme),
                    _statsText,
                    actions,
                    _statusText,
                },
            }));

        RefreshStats();
    }

    private void RefreshStats()
    {
        var dbPath = AppPaths.DatabasePath(_host.DataRoot);
        var dbBytes = File.Exists(dbPath) ? new FileInfo(dbPath).Length : 0;
        var convCount = _host.Conversations.List().Count;
        var msgCount = _host.Conversations.CountAllMessages();
        var captureCount = _host.Captures.Count();
        var noteCount = _host.Notes.Count();
        var todoCount = _host.Todos.Count();
        var validIds = _host.Conversations.List().Select(c => c.Id);
        var orphanCount = _host.Attachments.CountOrphanDirectories(validIds);

        _statsText.Text =
            $"数据库大小：{AppUtilities.FormatBytes(dbBytes)}\n" +
            $"对话：{convCount} · 消息：{msgCount}\n" +
            $"速记：{captureCount} · 笔记：{noteCount} · 待办：{todoCount}\n" +
            $"孤儿附件目录：{orphanCount}";
    }

    private async Task BackupAsync()
    {
        var target = await _host.Dialogs.PickSaveFileAsync(_ownerWindow, $"mochi-backup-{DateTime.Now:yyyyMMdd-HHmm}.db", "SQLite 数据库", ".db");
        if (target is null) return;
        try
        {
            _host.Database.BackupTo(target);
            _statusText.Text = "已备份到：" + target;
            _statusText.Foreground = _host.Theme.Brush("MochiSuccessBrush");
        }
        catch (Exception ex)
        {
            _statusText.Text = "备份失败：" + ex.Message;
            _statusText.Foreground = _host.Theme.Brush("MochiDangerBrush");
        }
    }

    private void CleanupOrphans()
    {
        var validIds = _host.Conversations.List().Select(c => c.Id);
        var (removedDirs, freedBytes) = _host.Attachments.CleanupOrphanDirectories(validIds);
        _statusText.Text = removedDirs == 0
            ? "没有需要清理的孤儿附件目录。"
            : $"已清理 {removedDirs} 个孤儿附件目录，释放 {AppUtilities.FormatBytes(freedBytes)}。";
        _statusText.Foreground = _host.Theme.Brush("MochiSuccessBrush");
        RefreshStats();
    }
}
