using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Windows.Storage.Pickers;

namespace Mochi.App.Features.Settings.Sections;

public sealed partial class DataSettingsView : UserControl
{
    private readonly AppServices _services;
    private int _orphanCount;
    private long _orphanBytes;

    public DataSettingsView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        DataRootText.Text = _services.DataRoot;
        Loaded += (_, _) => LoadStats();
    }

    private void LoadStats()
    {
        try
        {
            var sessions = _services.Sessions.ListSessions();
            var messages = _services.Sessions.CountAllMessages();
            StatsText.Text = $"会话 {sessions.Count} · 消息 {messages} · 笔记 {_services.Data.ListNotes().Count} · 待办 {_services.Data.ListTodos("all").Count} · 碎片 {_services.Data.ListFragments().Count} · 模板 {_services.Templates.List().Count} · MCP 服务 {_services.McpServers.List().Count}";
            (_orphanCount, _orphanBytes) = _services.Attachments.CountOrphanDirectories(sessions.Select(session => session.Id));
            OrphanText.Text = _orphanCount == 0
                ? "孤立附件目录：无"
                : $"孤立附件目录：{_orphanCount} 个（共 {FormatBytes(_orphanBytes)}），不属于任何现有会话。";
            CleanupAttachmentsButton.IsEnabled = _orphanCount > 0;
        }
        catch (Exception exception)
        {
            StatsText.Text = "统计失败：" + exception.Message;
            OrphanText.Text = "";
            CleanupAttachmentsButton.IsEnabled = false;
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:F1} KB";
        }

        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    private void OpenDataDir_Click(object sender, RoutedEventArgs e)
        => AppHelpers.OpenFolderInExplorer(_services.DataRoot, StatusBar);

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = "mochi-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            };
            picker.FileTypeChoices.Add("SQLite 数据库", new List<string> { ".db" });
            if (!AppHelpers.InitPicker(picker))
            {
                return;
            }

            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            var targetPath = file.Path;
            var tempPath = targetPath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            BackupButton.IsEnabled = false;
            try
            {
                await Task.Run(() =>
                {
                    try
                    {
                        using var connection = _services.Db.Open();
                        using var command = connection.CreateCommand();
                        command.CommandText = "VACUUM INTO $path";
                        command.Parameters.AddWithValue("$path", tempPath);
                        command.ExecuteNonQuery();
                        File.Move(tempPath, targetPath, overwrite: true);
                    }
                    finally
                    {
                        if (File.Exists(tempPath))
                        {
                            try
                            {
                                File.Delete(tempPath);
                            }
                            catch (IOException)
                            {
                            }
                        }
                    }
                });
                StatusBar.ShowMessage("已备份到 " + targetPath, InfoBarSeverity.Success);
            }
            finally
            {
                BackupButton.IsEnabled = true;
            }
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage("备份失败：" + exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void CleanupAttachments_Click(object sender, RoutedEventArgs e)
    {
        if (_orphanCount == 0)
        {
            return;
        }

        var confirmed = await AppHelpers.ConfirmAsync(
            XamlRoot,
            "清理孤立附件",
            $"确定删除 {_orphanCount} 个孤立附件目录（约 {FormatBytes(_orphanBytes)}）吗？这些目录不对应任何现有会话。",
            "清理");
        if (!confirmed)
        {
            return;
        }

        CleanupAttachmentsButton.IsEnabled = false;
        try
        {
            var validIds = _services.Sessions.ListSessions().Select(session => session.Id).ToList();
            var (removed, freed) = await Task.Run(() => _services.Attachments.CleanupOrphanDirectories(validIds));
            LoadStats();
            StatusBar.ShowMessage($"已清理 {removed} 个目录，释放 {FormatBytes(freed)}。", InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            LoadStats();
            StatusBar.ShowMessage("清理失败：" + exception.Message, InfoBarSeverity.Error);
        }
    }
}
