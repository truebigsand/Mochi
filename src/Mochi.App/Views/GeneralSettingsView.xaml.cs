using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Data;
using Windows.Storage.Pickers;

namespace Mochi.App.Views;

public sealed partial class GeneralSettingsView : UserControl
{
    private readonly AppServices _services;
    private bool _initialized;

    public GeneralSettingsView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            LoadAll();
        };
    }

    private void LoadAll()
    {
        DefaultDirBox.Text = _services.Settings.GetDefaultWorkingDirectory();
        RefreshList(WhitelistList, WhitelistEmpty, _services.Settings.GetWhitelistDirectories());
        RefreshList(ExtraSkillsList, ExtraSkillsEmpty, _services.Settings.Get("extraSkillDirectories", new List<string>()));
        OtelEnabledBox.IsChecked = _services.Settings.Get("otelEnabled", false);
        OtelEndpointBox.Text = _services.Settings.Get<string?>("otelEndpoint", null) ?? "";
        SkillsHint.Text = "应用技能目录：" + MochiPaths.SkillsDirectory(_services.DataRoot) + "（每个技能一个子目录，包含 SKILL.md）。工作区技能目录：<工作区>/.agents/skills 与 <工作区>/skills。额外目录：";
        DataRootText.Text = _services.DataRoot;
    }

    private static void RefreshList(ListView list, TextBlock empty, IEnumerable<string> values)
    {
        list.Items.Clear();
        foreach (var value in values)
        {
            var listItem = new ListViewItem { Tag = value, Content = new TextBlock { Text = value, TextTrimming = TextTrimming.CharacterEllipsis } };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(listItem, value);
            ToolTipService.SetToolTip(listItem, value);
            list.Items.Add(listItem);
        }

        empty.Visibility = list.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowStatus(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = "";
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private async Task<string?> PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch (Exception exception)
        {
            ShowStatus("选择目录失败：" + exception.Message, InfoBarSeverity.Error);
            return null;
        }
    }

    private async void ChooseDefault_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickFolderAsync();
        if (path is not null)
        {
            DefaultDirBox.Text = path;
            SaveDefaultDirectory();
        }
    }

    private void SaveDefault_Click(object sender, RoutedEventArgs e) => SaveDefaultDirectory();

    private void SaveDefaultDirectory()
    {
        var path = DefaultDirBox.Text.Trim();
        if (path.Length == 0)
        {
            ShowStatus("默认工作目录不能为空。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            var full = Path.GetFullPath(path);
            Directory.CreateDirectory(full);
            _services.Settings.SetDefaultWorkingDirectory(full);
            DefaultDirBox.Text = full;
            ShowStatus("已保存默认工作目录。");
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void AddWhitelist_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickFolderAsync();
        if (path is null)
        {
            return;
        }

        try
        {
            if (_services.Settings.AddWhitelistDirectory(path))
            {
                RefreshList(WhitelistList, WhitelistEmpty, _services.Settings.GetWhitelistDirectories());
                ShowStatus("已加入白名单。新增会话后生效。");
            }
            else
            {
                ShowStatus("这个目录已经在白名单中。", InfoBarSeverity.Informational);
            }
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void RemoveWhitelist_Click(object sender, RoutedEventArgs e)
    {
        if (WhitelistList.SelectedItem is not ListViewItem { Tag: string path })
        {
            ShowStatus("先选择要移除的目录。", InfoBarSeverity.Warning);
            return;
        }

        _services.Settings.RemoveWhitelistDirectory(path);
        RefreshList(WhitelistList, WhitelistEmpty, _services.Settings.GetWhitelistDirectories());
        ShowStatus("已移除白名单目录。");
    }

    private async void AddSkillDir_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickFolderAsync();
        if (path is null)
        {
            return;
        }

        var directories = _services.Settings.Get("extraSkillDirectories", new List<string>());
        if (!directories.Any(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)))
        {
            directories.Add(path);
            _services.Settings.Set("extraSkillDirectories", directories);
            RefreshList(ExtraSkillsList, ExtraSkillsEmpty, directories);
            ShowStatus("已添加技能目录。");
        }
        else
        {
            ShowStatus("这个目录已经添加。", InfoBarSeverity.Informational);
        }
    }

    private void RemoveSkillDir_Click(object sender, RoutedEventArgs e)
    {
        if (ExtraSkillsList.SelectedItem is not ListViewItem { Tag: string path })
        {
            ShowStatus("先选择要移除的目录。", InfoBarSeverity.Warning);
            return;
        }

        var directories = _services.Settings.Get("extraSkillDirectories", new List<string>());
        directories.RemoveAll(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase));
        _services.Settings.Set("extraSkillDirectories", directories);
        RefreshList(ExtraSkillsList, ExtraSkillsEmpty, directories);
        ShowStatus("已移除技能目录。");
    }

    private void SaveOtel_Click(object sender, RoutedEventArgs e)
    {
        _services.Settings.Set("otelEnabled", OtelEnabledBox.IsChecked == true);
        _services.Settings.Set("otelEndpoint", OtelEndpointBox.Text.Trim());
        ShowStatus("已保存遥测设置。重启应用后生效。");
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
}
