using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Data;

namespace Mochi.App.Features.Settings.Sections;

public sealed partial class PetStartupSettingsView : UserControl
{
    private static readonly uint[] ModifierValues = [0x0001 | 0x0002, 0x0002 | 0x0004, 0x0001 | 0x0004, 0x0001 | 0x0002 | 0x0004];
    private readonly AppServices _services;

    public PetStartupSettingsView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        for (var index = 0; index < 26; index++)
        {
            KeyBox.Items.Add(((char)('A' + index)).ToString());
        }

        ModifiersBox.SelectionChanged += (_, _) => RefreshHotkeyStatus();
        KeyBox.SelectionChanged += (_, _) => RefreshHotkeyStatus();
        Loaded += (_, _) => LoadState();
    }

    private void LoadState()
    {
        PetVisibleBox.IsChecked = _services.Settings.Get(SettingKeys.PetVisible, true);
        PetTopmostBox.IsChecked = _services.Settings.Get(SettingKeys.PetTopmost, true);
        SendKeyBox.SelectedIndex = _services.Settings.Get(SettingKeys.SendKeyMode, "enter") == "ctrlenter" ? 1 : 0;
        var modifiers = (uint)_services.Settings.Get(SettingKeys.HotkeyModifiers, 0x0003);
        var key = (uint)_services.Settings.Get(SettingKeys.HotkeyVirtualKey, 0x4D);
        var modifierIndex = Array.IndexOf(ModifierValues, modifiers);
        ModifiersBox.SelectedIndex = modifierIndex >= 0 ? modifierIndex : 0;
        var keyIndex = (int)key - 0x41;
        KeyBox.SelectedIndex = keyIndex is >= 0 and < 26 ? keyIndex : 12;

        if (AutostartService.IsPackaged())
        {
            AutostartBox.IsChecked = false;
            AutostartBox.IsEnabled = false;
            AutostartHintText.Text = "MSIX 安装版本不支持在此处写入注册表启动项，请在系统「设置 → 应用 → 启动」中管理。";
            AutostartHintText.Visibility = Visibility.Visible;
        }
        else
        {
            AutostartBox.IsEnabled = true;
            AutostartBox.IsChecked = AutostartService.IsEnabled();
            var stale = AutostartService.GetStaleConfiguredPath();
            if (stale is not null)
            {
                AutostartHintText.Text = $"检测到旧的开机自启项指向其他路径：{stale}。勾选保存可更新为当前程序路径，取消勾选保存可移除。";
                AutostartHintText.Visibility = Visibility.Visible;
            }
            else
            {
                AutostartHintText.Visibility = Visibility.Collapsed;
            }
        }

        RefreshHotkeyStatus();
    }

    private void RefreshHotkeyStatus()
    {
        var registered = (Application.Current as App)?.IsHotkeyRegistered ?? false;
        var savedModifiers = (uint)_services.Settings.Get(SettingKeys.HotkeyModifiers, 0x0003);
        var savedKey = (uint)_services.Settings.Get(SettingKeys.HotkeyVirtualKey, 0x4D);
        var pending = false;
        if (ModifiersBox.SelectedIndex >= 0 && KeyBox.SelectedIndex >= 0)
        {
            pending = ModifierValues[ModifiersBox.SelectedIndex] != savedModifiers
                || (uint)(0x41 + KeyBox.SelectedIndex) != savedKey;
        }

        if (pending)
        {
            HotkeyStatusText.Text = "当前选择的快捷键尚未应用，请点击「应用快捷键」。";
        }
        else
        {
            HotkeyStatusText.Text = registered
                ? "当前全局快捷键已注册。"
                : "当前全局快捷键未注册，可能被其他程序占用；请换一个组合后点击「应用快捷键」。";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _services.Settings.Set(SettingKeys.SendKeyMode, SendKeyBox.SelectedIndex == 1 ? "ctrlenter" : "enter");
            var visible = PetVisibleBox.IsChecked == true;
            var topmost = PetTopmostBox.IsChecked == true;
            _services.Settings.Set(SettingKeys.PetVisible, visible);
            _services.Settings.Set(SettingKeys.PetTopmost, topmost);
            if (Application.Current is App app)
            {
                app.ApplyPetVisibility(visible);
                app.ApplyPetTopmost(topmost);
            }

            string? autostartError = null;
            if (!AutostartService.IsPackaged())
            {
                try
                {
                    var wantAutostart = AutostartBox.IsChecked == true;
                    var hasStale = AutostartService.GetStaleConfiguredPath() is not null;
                    if (wantAutostart != AutostartService.IsEnabled() || hasStale)
                    {
                        AutostartService.SetEnabled(wantAutostart);
                    }
                }
                catch (Exception exception)
                {
                    autostartError = exception.Message;
                    AutostartBox.IsChecked = AutostartService.IsEnabled();
                }

                AutostartHintText.Visibility = AutostartService.GetStaleConfiguredPath() is null
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }

            if (autostartError is not null)
            {
                StatusBar.ShowMessage("设置已保存，但开机自启设置失败：" + autostartError, InfoBarSeverity.Warning);
            }
            else
            {
                StatusBar.ShowMessage("已保存。", InfoBarSeverity.Success);
            }
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void ApplyHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (ModifiersBox.SelectedIndex < 0 || KeyBox.SelectedIndex < 0)
        {
            StatusBar.ShowMessage("请选择修饰键和字母。", InfoBarSeverity.Warning);
            return;
        }

        if (Application.Current is not App app)
        {
            StatusBar.ShowMessage("无法访问应用实例。", InfoBarSeverity.Error);
            return;
        }

        var modifiers = ModifierValues[ModifiersBox.SelectedIndex];
        var key = (uint)(0x41 + KeyBox.SelectedIndex);
        if (app.ApplyHotkey(modifiers, key))
        {
            _services.Settings.Set(SettingKeys.HotkeyModifiers, (int)modifiers);
            _services.Settings.Set(SettingKeys.HotkeyVirtualKey, (int)key);
            var modifierLabel = ((ComboBoxItem)ModifiersBox.SelectedItem).Content?.ToString() ?? "";
            StatusBar.ShowMessage($"已应用快捷键：{modifierLabel} + {(char)key}", InfoBarSeverity.Success);
            RefreshHotkeyStatus();
        }
        else
        {
            StatusBar.ShowMessage("快捷键已被其他程序占用或无法注册，已保留原快捷键。", InfoBarSeverity.Warning);
            RefreshHotkeyStatus();
        }
    }
}