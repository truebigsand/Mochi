using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Data;
using Windows.Storage.Pickers;

namespace Mochi.App.Features.Settings.Sections;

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
            if (!_initialized)
            {
                _initialized = true;
                DefaultDirBox.Text = _services.Settings.GetDefaultWorkingDirectory();
                OtelEnabledBox.IsChecked = _services.Settings.Get(SettingKeys.OtelEnabled, false);
                OtelEndpointBox.Text = _services.Settings.Get<string?>(SettingKeys.OtelEndpoint, null) ?? "";
                SkillsHint.Text = "应用技能目录：" + MochiPaths.SkillsDirectory(_services.DataRoot) + "（每个技能一个子目录，包含 SKILL.md）。工作区技能目录：<工作区>/.agents/skills 与 <工作区>/skills。";
                DataRootText.Text = _services.DataRoot;
            }

            RefreshList(WhitelistList, WhitelistEmpty, _services.Settings.GetWhitelistDirectories());
            RefreshList(ExtraSkillsList, ExtraSkillsEmpty, _services.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>()));
        };
    }

    private static void RefreshList(ListView list, TextBlock empty, IEnumerable<string> values)
    {
        list.Items.Clear();
        foreach (var value in values)
        {
            var listItem = AppHelpers.BuildSettingsListItem(value);
            listItem.Tag = value;
            list.Items.Add(listItem);
        }

        empty.Visibility = list.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task<string?> PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            if (!AppHelpers.InitPicker(picker))
            {
                return null;
            }

            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage("选择目录失败：" + exception.Message, InfoBarSeverity.Error);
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
            StatusBar.ShowMessage("默认工作目录不能为空。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            var full = Path.GetFullPath(path);
            Directory.CreateDirectory(full);
            _services.Settings.SetDefaultWorkingDirectory(full);
            DefaultDirBox.Text = full;
            StatusBar.ShowMessage("已保存默认工作目录。", InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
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
                StatusBar.ShowMessage("已加入白名单。新增会话后生效。", InfoBarSeverity.Success);
            }
            else
            {
                StatusBar.ShowMessage("这个目录已经在白名单中。", InfoBarSeverity.Informational);
            }
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void RemoveWhitelist_Click(object sender, RoutedEventArgs e)
    {
        if (WhitelistList.SelectedItem is not ListViewItem { Tag: string path })
        {
            StatusBar.ShowMessage("先选择要移除的目录。", InfoBarSeverity.Warning);
            return;
        }

        _services.Settings.RemoveWhitelistDirectory(path);
        RefreshList(WhitelistList, WhitelistEmpty, _services.Settings.GetWhitelistDirectories());
        StatusBar.ShowMessage("已移除白名单目录。", InfoBarSeverity.Success);
    }

    private async void AddSkillDir_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickFolderAsync();
        if (path is null)
        {
            return;
        }

        try
        {
            var full = Path.GetFullPath(path);
            var directories = _services.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>());
            if (!directories.Any(existing => string.Equals(existing, full, StringComparison.OrdinalIgnoreCase)))
            {
                directories.Add(full);
                _services.Settings.Set(SettingKeys.ExtraSkillDirectories, directories);
                RefreshList(ExtraSkillsList, ExtraSkillsEmpty, directories);
                StatusBar.ShowMessage("已添加技能目录。", InfoBarSeverity.Success);
            }
            else
            {
                StatusBar.ShowMessage("这个目录已经添加。", InfoBarSeverity.Informational);
            }
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage("添加技能目录失败：" + exception.Message, InfoBarSeverity.Error);
        }
    }

    private void RemoveSkillDir_Click(object sender, RoutedEventArgs e)
    {
        if (ExtraSkillsList.SelectedItem is not ListViewItem { Tag: string path })
        {
            StatusBar.ShowMessage("先选择要移除的目录。", InfoBarSeverity.Warning);
            return;
        }

        var directories = _services.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>());
        directories.RemoveAll(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase));
        _services.Settings.Set(SettingKeys.ExtraSkillDirectories, directories);
        RefreshList(ExtraSkillsList, ExtraSkillsEmpty, directories);
        StatusBar.ShowMessage("已移除技能目录。", InfoBarSeverity.Success);
    }

    private void SaveOtel_Click(object sender, RoutedEventArgs e)
    {
        var endpoint = OtelEndpointBox.Text.Trim();
        if (endpoint.Length > 0 && (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
        {
            StatusBar.ShowMessage("遥测端点必须是有效的 http:// 或 https:// 地址。", InfoBarSeverity.Warning);
            return;
        }

        _services.Settings.Set(SettingKeys.OtelEnabled, OtelEnabledBox.IsChecked == true);
        _services.Settings.Set(SettingKeys.OtelEndpoint, endpoint);
        StatusBar.ShowMessage("已保存遥测设置。重启应用后生效。", InfoBarSeverity.Success);
    }

    private void OpenDataDir_Click(object sender, RoutedEventArgs e)
        => AppHelpers.OpenFolderInExplorer(_services.DataRoot, StatusBar);
}
