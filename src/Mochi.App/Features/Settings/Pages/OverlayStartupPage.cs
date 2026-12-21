using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.Core.Storage;
using Mochi.App.Common;
using Mochi.App.Platform;

namespace Mochi.App.Features.Settings.Pages;

public sealed class OverlayStartupPage : UserControl
{
    private static readonly uint[] ModifierValues =
    [
        0x0001 | 0x0002,          // Ctrl + Alt
        0x0002 | 0x0004,          // Ctrl + Shift
        0x0001 | 0x0004,          // Alt + Shift
        0x0001 | 0x0002 | 0x0004, // Ctrl + Alt + Shift
    ];

    public OverlayStartupPage(AppHost host)
    {
        var theme = host.Theme;
        var app = Application.Current as App;
        var overlayStatus = SettingsUi.MakeStatus(theme);
        var hotkeyStatus = SettingsUi.MakeStatus(theme);
        var startupStatus = SettingsUi.MakeStatus(theme);

        var visibleCheck = new CheckBox
        {
            Content = "显示轻量悬浮窗（关闭后仍驻留系统托盘，可通过托盘或快捷键唤起）",
            IsChecked = app?.IsOverlayVisible ?? host.Settings.Get(SettingKeys.OverlayVisible, true),
        };
        visibleCheck.Click += (_, _) =>
        {
            var visible = visibleCheck.IsChecked == true;
            app?.SetOverlayVisible(visible);
            overlayStatus.Text = visible ? "已显示轻量悬浮窗。" : "已隐藏轻量悬浮窗（仍可通过托盘或快捷键唤起）。";
            overlayStatus.Foreground = theme.Brush("MochiSuccessBrush");
        };

        var topmostCheck = new CheckBox
        {
            Content = "悬浮窗始终置顶",
            IsChecked = host.Settings.Get(SettingKeys.OverlayTopmost, true),
        };
        topmostCheck.Click += (_, _) =>
        {
            host.Settings.Set(SettingKeys.OverlayTopmost, topmostCheck.IsChecked == true);
            app?.ApplyOverlayTopmost();
            overlayStatus.Text = "已更新悬浮窗置顶设置。";
            overlayStatus.Foreground = theme.Brush("MochiSuccessBrush");
        };

        var snapCheck = new CheckBox
        {
            Content = "拖动悬浮窗靠近屏幕左右边缘时自动贴边吸附",
            IsChecked = host.Settings.Get(SettingKeys.OverlaySnapEdge, true),
        };
        snapCheck.Click += (_, _) => host.Settings.Set(SettingKeys.OverlaySnapEdge, snapCheck.IsChecked == true);

        var closeToTrayCheck = new CheckBox
        {
            Content = "关闭主窗口时隐藏到系统托盘常驻（仅托盘右键「退出 Mochi」结束应用）",
            IsChecked = host.Settings.Get(SettingKeys.CloseToTray, true),
        };
        closeToTrayCheck.Click += (_, _) =>
        {
            host.Settings.Set(SettingKeys.CloseToTray, closeToTrayCheck.IsChecked == true);
            overlayStatus.Text = closeToTrayCheck.IsChecked == true
                ? "关闭主窗口将收进系统托盘后台常驻。"
                : "关闭主窗口将直接退出应用。";
            overlayStatus.Foreground = theme.Brush("MochiSuccessBrush");
        };

        var toggleOverlayBtn = SettingsUi.MakeButton("显示 / 隐藏悬浮窗", "OutlineButtonStyle", () =>
        {
            host.Navigation.RequestOverlayToggle();
            visibleCheck.IsChecked = app?.IsOverlayVisible ?? visibleCheck.IsChecked;
        });

        var trayHint = new TextBlock
        {
            Text = app?.HasTray == true
                ? "系统托盘已就绪：左键托盘图标呼出主窗口，右键打开快捷菜单或退出。"
                : "当前环境未初始化系统托盘图标。",
            FontSize = 12,
            Foreground = theme.Brush(app?.HasTray == true ? "MochiTextSecondaryBrush" : "MochiWarningBrush"),
            TextWrapping = TextWrapping.Wrap,
        };

        var modsCombo = new ComboBox { Width = 170 };
        modsCombo.Items.Add(new ComboBoxItem { Content = "Ctrl + Alt" });
        modsCombo.Items.Add(new ComboBoxItem { Content = "Ctrl + Shift" });
        modsCombo.Items.Add(new ComboBoxItem { Content = "Alt + Shift" });
        modsCombo.Items.Add(new ComboBoxItem { Content = "Ctrl + Alt + Shift" });

        var keyCombo = new ComboBox { Width = 84 };
        for (var i = 0; i < 26; i++)
        {
            keyCombo.Items.Add(((char)('A' + i)).ToString());
        }

        var savedMods = host.Settings.Get<uint>(SettingKeys.HotkeyModifiers, 0x0003);
        var savedVk = host.Settings.Get<uint>(SettingKeys.HotkeyVirtualKey, 0x4D);
        var modIndex = Array.IndexOf(ModifierValues, savedMods);
        modsCombo.SelectedIndex = modIndex >= 0 ? modIndex : 0;
        var keyIndex = (int)savedVk - 0x41;
        keyCombo.SelectedIndex = keyIndex is >= 0 and < 26 ? keyIndex : 12;

        hotkeyStatus.Text = $"当前：{AppUtilities.FormatHotkey(savedMods, savedVk)}" + (app?.HotkeyRegistered == true ? "（已注册）" : "（未注册或被占用）");
        hotkeyStatus.Foreground = theme.Brush(app?.HotkeyRegistered == true ? "MochiSuccessBrush" : "MochiWarningBrush");

        var applyHotkeyBtn = SettingsUi.MakeButton("应用快捷键", "OutlineButtonStyle", () =>
        {
            var mods = ModifierValues[Math.Clamp(modsCombo.SelectedIndex, 0, ModifierValues.Length - 1)];
            var vk = (uint)(0x41 + Math.Clamp(keyCombo.SelectedIndex, 0, 25));
            var ok = app?.UpdateHotkey(mods, vk) == true;
            if (ok)
            {
                host.Settings.Set(SettingKeys.HotkeyModifiers, mods);
                host.Settings.Set(SettingKeys.HotkeyVirtualKey, vk);
                hotkeyStatus.Text = $"已应用：{AppUtilities.FormatHotkey(mods, vk)}（已注册）";
                hotkeyStatus.Foreground = theme.Brush("MochiSuccessBrush");
            }
            else
            {
                hotkeyStatus.Text = $"{AppUtilities.FormatHotkey(mods, vk)} 注册失败，可能被其他程序占用，已保留原快捷键。";
                hotkeyStatus.Foreground = theme.Brush("MochiDangerBrush");
            }
        });

        var startupPanel = new StackPanel { Spacing = 8 };
        if (AutostartService.IsPackaged())
        {
            startupPanel.Children.Add(new TextBlock
            {
                Text = "当前为 MSIX 安装版本，请在系统「设置 → 应用 → 启动」中管理开机启动。",
                FontSize = 13,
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
                    startupStatus.Text = "已更新启动项设置。";
                    startupStatus.Foreground = theme.Brush("MochiSuccessBrush");
                }
                catch (Exception ex)
                {
                    startupStatus.Text = ex.Message;
                    startupStatus.Foreground = theme.Brush("MochiDangerBrush");
                }
            };
            startupPanel.Children.Add(autostartCheck);

            if (AutostartService.GetStaleConfiguredPath() is { } stale)
            {
                startupPanel.Children.Add(new TextBlock
                {
                    Text = $"检测到其他路径的启动项：{stale}，勾选后可覆盖为当前路径。",
                    FontSize = 12,
                    Foreground = theme.Brush("MochiWarningBrush"),
                    TextWrapping = TextWrapping.Wrap,
                });
            }
        }

        startupPanel.Children.Add(startupStatus);

        Content = SettingsUi.BuildPage(
            "悬浮窗与常驻",
            "配置轻量悬浮窗、托盘常驻行为、全局唤起快捷键与开机启动。",
            theme,
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    visibleCheck,
                    topmostCheck,
                    snapCheck,
                    closeToTrayCheck,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { toggleOverlayBtn, overlayStatus } },
                    trayHint,
                },
            }),
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "全局唤起快捷键", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { modsCombo, keyCombo, applyHotkeyBtn } },
                    hotkeyStatus,
                },
            }),
            SettingsUi.Card(theme, startupPanel));
    }
}
