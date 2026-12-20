using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Windows.Storage.Pickers;

namespace Mochi.App.Views;

public sealed partial class DataSettingsView : UserControl
{
    private readonly AppServices _services;

    public DataSettingsView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        DataRootText.Text = _services.DataRoot;
        LoadStats();
        Loaded += (_, _) => LoadStats();
    }

    private void LoadStats()
    {
        try
        {
            var sessions = _services.Sessions.ListSessions();
            var messages = sessions.Sum(session => _services.Sessions.GetMessages(session.Id).Count);
            StatsText.Text = $"会话 {sessions.Count} · 消息 {messages} · 笔记 {_services.Data.ListNotes().Count} · 待办 {_services.Data.ListTodos("all").Count} · 碎片 {_services.Data.ListFragments().Count} · 模板 {_services.Templates.List().Count} · MCP 服务 {_services.McpServers.List().Count}";
        }
        catch (Exception exception)
        {
            StatsText.Text = "统计失败：" + exception.Message;
        }
    }

    private void ShowStatus(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = "";
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private void OpenDataDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_services.DataRoot);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_services.DataRoot}\"") { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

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
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            BackupButton.IsEnabled = false;
            try
            {
                if (File.Exists(file.Path))
                {
                    File.Delete(file.Path);
                }

                using var connection = _services.Db.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "VACUUM INTO $path";
                command.Parameters.AddWithValue("$path", file.Path);
                command.ExecuteNonQuery();
                ShowStatus("已备份到 " + file.Path);
            }
            finally
            {
                BackupButton.IsEnabled = true;
            }
        }
        catch (Exception exception)
        {
            ShowStatus("备份失败：" + exception.Message, InfoBarSeverity.Error);
        }
    }
}
