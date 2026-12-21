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
    private readonly TextBlock _statusText;

    public WorkspaceRulesPage(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);

        var defaultDirBox = new TextBox { Text = host.Settings.GetDefaultWorkingDirectory(), IsReadOnly = true };
        var pickDefaultBtn = SettingsUi.MakeButton("更改目录", "OutlineButtonStyle", async () =>
        {
            var folder = await host.Dialogs.PickFolderAsync(ownerWindow);
            if (folder is null) return;
            host.Settings.SetDefaultWorkingDirectory(folder);
            defaultDirBox.Text = folder;
        });

        var addWhitelistBtn = SettingsUi.MakeButton("添加白名单目录", "OutlineButtonStyle", async () =>
        {
            var folder = await host.Dialogs.PickFolderAsync(ownerWindow);
            if (folder is null) return;
            try
            {
                host.Settings.AddWhitelistDirectory(folder);
                RefreshWhitelist();
                _statusText.Text = "已添加白名单目录。";
                _statusText.Foreground = theme.Brush("MochiSuccessBrush");
            }
            catch (Exception ex)
            {
                _statusText.Text = ex.Message;
                _statusText.Foreground = theme.Brush("MochiDangerBrush");
            }
        });

        var addSkillBtn = SettingsUi.MakeButton("添加技能目录", "OutlineButtonStyle", async () =>
        {
            var folder = await host.Dialogs.PickFolderAsync(ownerWindow);
            if (folder is null) return;
            var list = host.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>());
            if (!list.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(folder);
                host.Settings.Set(SettingKeys.ExtraSkillDirectories, list);
                RefreshSkills();
            }
        });

        var otelCheck = new CheckBox { Content = "启用 OpenTelemetry OTLP 链路导出", IsChecked = host.Settings.Get(SettingKeys.OtelEnabled, false) };
        var otelBox = new TextBox { Text = host.Settings.Get(SettingKeys.OtelEndpoint, ""), PlaceholderText = "http://localhost:4317" };
        var saveOtelBtn = SettingsUi.MakeButton("保存遥测设置", "PrimaryButtonStyle", () =>
        {
            var endpoint = otelBox.Text.Trim();
            if (otelCheck.IsChecked == true && endpoint.Length > 0 && !NetworkGuard.IsHttpOrHttps(endpoint, out Uri? _))
            {
                SettingsUi.ShowStatus(_statusText, theme, "OTLP Endpoint 必须是有效的 http:// 或 https:// 地址。", isError: true);
                return;
            }

            try
            {
                host.Settings.Set(SettingKeys.OtelEnabled, otelCheck.IsChecked == true);
                host.Settings.Set(SettingKeys.OtelEndpoint, endpoint);
                host.Telemetry.TryStart();
                SettingsUi.ShowStatus(_statusText, theme, "已保存并应用遥测设置。", isError: false);
            }
            catch (Exception ex)
            {
                SettingsUi.ShowStatus(_statusText, theme, "应用遥测设置失败：" + ex.Message, isError: true);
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
                    pickDefaultBtn,
                },
            }),
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "白名单目录", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    _whitelistPanel,
                    addWhitelistBtn,
                },
            }),
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "额外技能目录 (Agent Skills)", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    _skillsPanel,
                    addSkillBtn,
                },
            }),
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    otelCheck,
                    SettingsUi.Field("OTLP Endpoint", otelBox, theme),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { saveOtelBtn, _statusText } },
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
            _whitelistPanel.Children.Add(MakePathRow(captured, () =>
            {
                _host.Settings.RemoveWhitelistDirectory(captured);
                RefreshWhitelist();
            }));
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
            _skillsPanel.Children.Add(MakePathRow(captured, () =>
            {
                var list = _host.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>());
                list.RemoveAll(d => string.Equals(d, captured, StringComparison.OrdinalIgnoreCase));
                _host.Settings.Set(SettingKeys.ExtraSkillDirectories, list);
                RefreshSkills();
            }));
        }
    }

    private Grid MakePathRow(string path, Action onRemove)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = path, FontSize = 12, Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var btn = SettingsUi.MakeButton("移除", "GhostButtonStyle", onRemove);
        Grid.SetColumn(btn, 1);
        row.Children.Add(btn);
        return row;
    }
}
