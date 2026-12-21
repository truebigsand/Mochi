using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.Core.Security;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Settings.Pages;

public sealed class WorkspaceRulesPage : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly StackPanel _whitelistPanel = new() { Spacing = 4 };
    private readonly StackPanel _skillsPanel = new() { Spacing = 4 };
    private readonly TextBlock _defaultDirStatus;
    private readonly TextBlock _whitelistStatus;
    private readonly TextBlock _skillStatus;
    private readonly TextBlock _otelStatus;

    public WorkspaceRulesPage(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        var theme = host.Theme;
        _defaultDirStatus = SettingsUi.MakeStatus(theme);
        _whitelistStatus = SettingsUi.MakeStatus(theme);
        _skillStatus = SettingsUi.MakeStatus(theme);
        _otelStatus = SettingsUi.MakeStatus(theme);

        var defaultDirBox = new TextBox { Text = host.Settings.GetDefaultWorkingDirectory(), IsReadOnly = true };
        var pickDefaultBtn = SettingsUi.MakeButton("更改目录", "OutlineButtonStyle", async () =>
        {
            var folder = await host.Dialogs.PickFolderAsync(ownerWindow);
            if (folder is null) return;
            try
            {
                host.Settings.SetDefaultWorkingDirectory(folder);
                defaultDirBox.Text = host.Settings.GetDefaultWorkingDirectory();
                SettingsUi.ShowStatus(_defaultDirStatus, theme, "已更新默认工作目录。", isError: false);
            }
            catch (Exception ex)
            {
                SettingsUi.ShowStatus(_defaultDirStatus, theme, ex.Message, isError: true);
            }
        }, _defaultDirStatus, theme);

        var addWhitelistBtn = SettingsUi.MakeButton("添加白名单目录", "OutlineButtonStyle", async () =>
        {
            var folder = await host.Dialogs.PickFolderAsync(ownerWindow);
            if (folder is null) return;
            try
            {
                var added = host.Settings.AddWhitelistDirectory(folder);
                RefreshWhitelist();
                SettingsUi.ShowStatus(_whitelistStatus, theme, added ? "已添加白名单目录。" : "该目录已在白名单中。", isError: false);
            }
            catch (Exception ex)
            {
                SettingsUi.ShowStatus(_whitelistStatus, theme, ex.Message, isError: true);
            }
        }, _whitelistStatus, theme);

        var addSkillBtn = SettingsUi.MakeButton("添加技能目录", "OutlineButtonStyle", async () =>
        {
            var folder = await host.Dialogs.PickFolderAsync(ownerWindow);
            if (folder is null) return;
            try
            {
                var list = host.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>());
                if (!list.Contains(folder, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(folder);
                    host.Settings.Set(SettingKeys.ExtraSkillDirectories, list);
                    RefreshSkills();
                    SettingsUi.ShowStatus(_skillStatus, theme, "已添加技能目录。", isError: false);
                }
                else
                {
                    SettingsUi.ShowStatus(_skillStatus, theme, "该技能目录已存在。", isError: false);
                }
            }
            catch (Exception ex)
            {
                SettingsUi.ShowStatus(_skillStatus, theme, ex.Message, isError: true);
            }
        }, _skillStatus, theme);

        var otelCheck = new CheckBox { Content = "启用 OpenTelemetry OTLP 链路导出", IsChecked = host.Settings.Get(SettingKeys.OtelEnabled, false) };
        var otelBox = new TextBox { Text = host.Settings.Get(SettingKeys.OtelEndpoint, ""), PlaceholderText = "http://localhost:4317" };
        var saveOtelBtn = SettingsUi.MakeButton("保存遥测设置", "PrimaryButtonStyle", () =>
        {
            var enabled = otelCheck.IsChecked == true;
            var endpoint = otelBox.Text.Trim();
            if (enabled)
            {
                if (endpoint.Length == 0 || !NetworkGuard.IsHttpOrHttps(endpoint, out Uri? _))
                {
                    SettingsUi.ShowStatus(_otelStatus, theme, "启用 OTLP 导出时请填写有效的 http:// 或 https:// Endpoint 地址。", isError: true);
                    return;
                }
            }

            try
            {
                host.Settings.Set(SettingKeys.OtelEnabled, enabled);
                host.Settings.Set(SettingKeys.OtelEndpoint, endpoint);
                host.Telemetry.TryStart();
                SettingsUi.ShowStatus(_otelStatus, theme, "已保存并应用遥测设置。", isError: false);
            }
            catch (Exception ex)
            {
                SettingsUi.ShowStatus(_otelStatus, theme, "应用遥测设置失败：" + ex.Message, isError: true);
            }
        });

        Content = SettingsUi.BuildPage(
            "工作区与遥测",
            "管理默认目录、文件工具白名单、Agent Skills 目录与可选 OTLP 导出。",
            theme,
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    SettingsUi.Field("默认工作目录", defaultDirBox, theme),
                    SettingsUi.ActionBarWithStatus(_defaultDirStatus, pickDefaultBtn),
                },
            }),
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "白名单目录", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    _whitelistPanel,
                    SettingsUi.ActionBarWithStatus(_whitelistStatus, addWhitelistBtn),
                },
            }),
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "额外技能目录 (Agent Skills)", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    _skillsPanel,
                    SettingsUi.ActionBarWithStatus(_skillStatus, addSkillBtn),
                },
            }),
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    otelCheck,
                    SettingsUi.Field("OTLP Endpoint", otelBox, theme),
                    SettingsUi.ActionBarWithStatus(_otelStatus, saveOtelBtn),
                },
            }));

        RefreshWhitelist();
        RefreshSkills();
    }

    private void RefreshWhitelist()
    {
        _whitelistPanel.Children.Clear();
        var dirs = _host.Settings.GetWhitelistDirectories();
        if (dirs.Count == 0)
        {
            _whitelistPanel.Children.Add(new TextBlock { Text = "暂无额外白名单目录。", FontSize = 12, Foreground = _host.Theme.Brush("MochiTextMutedBrush") });
            return;
        }

        foreach (var dir in dirs)
        {
            var captured = dir;
            _whitelistPanel.Children.Add(MakePathRow(captured, async () =>
            {
                if (XamlRoot is null || !await _host.Dialogs.ConfirmAsync(XamlRoot, "移除白名单目录", $"确定移除「{captured}」吗？", "移除", "取消", danger: true))
                {
                    return;
                }

                try
                {
                    _host.Settings.RemoveWhitelistDirectory(captured);
                    RefreshWhitelist();
                    SettingsUi.ShowStatus(_whitelistStatus, _host.Theme, "已移除白名单目录。", isError: false);
                }
                catch (Exception ex)
                {
                    SettingsUi.ShowStatus(_whitelistStatus, _host.Theme, ex.Message, isError: true);
                }
            }, _whitelistStatus));
        }
    }

    private void RefreshSkills()
    {
        _skillsPanel.Children.Clear();
        var dirs = _host.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>());
        if (dirs.Count == 0)
        {
            _skillsPanel.Children.Add(new TextBlock { Text = "除应用内置 skills 目录外暂无额外目录。", FontSize = 12, Foreground = _host.Theme.Brush("MochiTextMutedBrush") });
            return;
        }

        foreach (var dir in dirs)
        {
            var captured = dir;
            _skillsPanel.Children.Add(MakePathRow(captured, async () =>
            {
                if (XamlRoot is null || !await _host.Dialogs.ConfirmAsync(XamlRoot, "移除技能目录", $"确定移除「{captured}」吗？", "移除", "取消", danger: true))
                {
                    return;
                }

                try
                {
                    var list = _host.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>());
                    list.RemoveAll(d => string.Equals(d, captured, StringComparison.OrdinalIgnoreCase));
                    _host.Settings.Set(SettingKeys.ExtraSkillDirectories, list);
                    RefreshSkills();
                    SettingsUi.ShowStatus(_skillStatus, _host.Theme, "已移除技能目录。", isError: false);
                }
                catch (Exception ex)
                {
                    SettingsUi.ShowStatus(_skillStatus, _host.Theme, ex.Message, isError: true);
                }
            }, _skillStatus));
        }
    }

    private Grid MakePathRow(string path, Func<Task> onRemove, TextBlock statusTarget)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = path, FontSize = 12, Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var btn = SettingsUi.MakeButton("移除", "GhostButtonStyle", onRemove, statusTarget, _host.Theme);
        Grid.SetColumn(btn, 1);
        row.Children.Add(btn);
        return row;
    }
}
