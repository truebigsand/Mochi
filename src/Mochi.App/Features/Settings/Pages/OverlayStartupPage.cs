using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Settings.Pages;

public sealed class OverlayStartupPage : UserControl
{
    public OverlayStartupPage(AppHost host)
    {
        var theme = host.Theme;
        var status = SettingsUi.MakeStatus(theme);

        var snapCheck = new CheckBox
        {
            Content = "拖动悬浮窗靠近屏幕左右边缘时自动贴边吸附（不自动隐藏）",
            IsChecked = host.Settings.Get(SettingKeys.OverlaySnapEdge, true),
        };
        snapCheck.Click += (_, _) => host.Settings.Set(SettingKeys.OverlaySnapEdge, snapCheck.IsChecked == true);

        var topmostCheck = new CheckBox
        {
            Content = "悬浮窗始终置顶",
            IsChecked = host.Settings.Get(SettingKeys.OverlayTopmost, true),
        };
        topmostCheck.Click += (_, _) => host.Settings.Set(SettingKeys.OverlayTopmost, topmostCheck.IsChecked == true);

        var toggleOverlayBtn = SettingsUi.MakeButton("显示 / 隐藏悬浮窗", "OutlineButtonStyle", () => host.Navigation.RequestOverlayToggle());

        var mods = host.Settings.Get<uint>(SettingKeys.HotkeyModifiers, 0x0003);
        var vk = host.Settings.Get<uint>(SettingKeys.HotkeyVirtualKey, 0x4D);
        var hotkeyText = new TextBlock
        {
            Text = $"当前全局快捷键：{AppUtilities.FormatHotkey(mods, vk)}" + ((Application.Current as App)?.HotkeyRegistered == true ? "（已注册）" : "（未注册或被占用）"),
            FontSize = 12.5,
            Foreground = theme.Brush("MochiTextSecondaryBrush"),
        };

        var startupPanel = new StackPanel { Spacing = 8 };
        if (AutostartService.IsPackaged())
        {
            startupPanel.Children.Add(new TextBlock
            {
                Text = "当前为 MSIX 安装版本，请在系统「设置 → 应用 → 启动」中管理开机启动。",
                FontSize = 12.5,
                Foreground = theme.Brush("MochiTextMutedBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        else
        {
            var autostartCheck = new CheckBox
            {
                Content = "随 Windows 登录自动启动",
                IsChecked = AutostartService.IsEnabled(),
            };
            autostartCheck.Click += (_, _) =>
            {
                try
                {
                    AutostartService.SetEnabled(autostartCheck.IsChecked == true);
                    status.Text = "已更新启动项设置。";
                    status.Foreground = theme.Brush("MochiSuccessBrush");
                }
                catch (Exception ex)
                {
                    status.Text = ex.Message;
                    status.Foreground = theme.Brush("MochiDangerBrush");
                }
            };
            startupPanel.Children.Add(autostartCheck);

            if (AutostartService.GetStaleConfiguredPath() is { } stale)
            {
                startupPanel.Children.Add(new TextBlock
                {
                    Text = $"检测到其他路径的启动项：{stale}，勾选后可覆盖为当前路径。",
                    FontSize = 11.5,
                    Foreground = theme.Brush("MochiWarningBrush"),
                    TextWrapping = TextWrapping.Wrap,
                });
            }
        }

        startupPanel.Children.Add(status);

        Content = SettingsUi.BuildPage(
            "悬浮窗与启动",
            "配置悬浮窗行为、全局唤起快捷键与开机启动。",
            theme,
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    snapCheck,
                    topmostCheck,
                    hotkeyText,
                    toggleOverlayBtn,
                },
            }),
            SettingsUi.Card(theme, startupPanel));
    }
}
