using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;

namespace Mochi.App.Views;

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

        PetVisibleBox.IsChecked = _services.Settings.Get("petVisible", true);
        PetTopmostBox.IsChecked = _services.Settings.Get("petTopmost", true);
        AutostartBox.IsChecked = AutostartService.IsEnabled();
        SendKeyBox.SelectedIndex = _services.Settings.Get("sendKeyMode", "enter") == "ctrlenter" ? 1 : 0;
        var modifiers = (uint)_services.Settings.Get("hotkeyModifiers", 0x0003);
        var key = (uint)_services.Settings.Get("hotkeyVirtualKey", 0x4D);
        var modifierIndex = Array.IndexOf(ModifierValues, modifiers);
        ModifiersBox.SelectedIndex = modifierIndex >= 0 ? modifierIndex : 0;
        var keyIndex = (int)key - 0x41;
        KeyBox.SelectedIndex = keyIndex is >= 0 and < 26 ? keyIndex : 12;
        RefreshHotkeyStatus();
    }

    private void RefreshHotkeyStatus()
    {
        var registered = (Application.Current as App)?.IsHotkeyRegistered ?? false;
        HotkeyStatusText.Text = registered
            ? "当前全局快捷键已注册。"
            : "当前全局快捷键未注册，可能被其他程序占用；请换一个组合后点击「应用快捷键」。";
    }

    private void ShowStatus(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = "";
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _services.Settings.Set("sendKeyMode", SendKeyBox.SelectedIndex == 1 ? "ctrlenter" : "enter");
            var visible = PetVisibleBox.IsChecked == true;
            var topmost = PetTopmostBox.IsChecked == true;
            _services.Settings.Set("petVisible", visible);
            _services.Settings.Set("petTopmost", topmost);
            if (Application.Current is App app)
            {
                app.ApplyPetVisibility(visible);
                app.ApplyPetTopmost(topmost);
            }

            string? autostartError = null;
            try
            {
                var wantAutostart = AutostartBox.IsChecked == true;
                if (wantAutostart != AutostartService.IsEnabled())
                {
                    AutostartService.SetEnabled(wantAutostart);
                }
            }
            catch (Exception exception)
            {
                autostartError = exception.Message;
                AutostartBox.IsChecked = AutostartService.IsEnabled();
            }

            if (autostartError is not null)
            {
                ShowStatus("设置已保存，但开机自启设置失败：" + autostartError, InfoBarSeverity.Warning);
            }
            else
            {
                ShowStatus("已保存。");
            }
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void ApplyHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (ModifiersBox.SelectedIndex < 0 || KeyBox.SelectedIndex < 0)
        {
            ShowStatus("请选择修饰键和字母。", InfoBarSeverity.Warning);
            return;
        }

        if (Application.Current is not App app)
        {
            ShowStatus("无法访问应用实例。", InfoBarSeverity.Error);
            return;
        }

        var modifiers = ModifierValues[ModifiersBox.SelectedIndex];
        var key = (uint)(0x41 + KeyBox.SelectedIndex);
        if (app.ApplyHotkey(modifiers, key))
        {
            _services.Settings.Set("hotkeyModifiers", (int)modifiers);
            _services.Settings.Set("hotkeyVirtualKey", (int)key);
            var modifierLabel = ((ComboBoxItem)ModifiersBox.SelectedItem).Content?.ToString() ?? "";
            ShowStatus($"已应用快捷键：{modifierLabel} + {(char)key}");
            RefreshHotkeyStatus();
        }
        else
        {
            ShowStatus("快捷键已被其他程序占用或无法注册，已保留原快捷键。", InfoBarSeverity.Warning);
            RefreshHotkeyStatus();
        }
    }
}