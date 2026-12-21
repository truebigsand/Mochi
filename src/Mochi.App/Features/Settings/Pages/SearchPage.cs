using Microsoft.UI.Xaml.Controls;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Settings.Pages;

public sealed class SearchPage : UserControl
{
    public SearchPage(AppHost host)
    {
        var theme = host.Theme;
        var config = host.Settings.GetSearchConfig();

        var enabledCheck = new CheckBox { Content = "在工作模式下启用联网搜索工具 (web_search)", IsChecked = config.Enabled };
        var providerCombo = new ComboBox { Width = 220 };
        providerCombo.Items.Add(new ComboBoxItem { Content = "Tavily", Tag = "tavily" });
        providerCombo.Items.Add(new ComboBoxItem { Content = "Brave Search", Tag = "brave" });
        providerCombo.Items.Add(new ComboBoxItem { Content = "Serper", Tag = "serper" });
        providerCombo.SelectedIndex = config.Provider.ToLowerInvariant() switch
        {
            "brave" => 1,
            "serper" => 2,
            _ => 0,
        };

        var keyBox = new PasswordBox { PlaceholderText = "API Key（留空保留已保存密钥）" };
        var status = SettingsUi.MakeStatus(theme);

        if (!string.IsNullOrEmpty(config.ApiKeyProtected) && !host.Secrets.TryUnprotect(config.ApiKeyProtected, out _, out var err))
        {
            status.Text = "现有密钥无法解密：" + err;
            status.Foreground = theme.Brush("MochiDangerBrush");
        }

        var saveBtn = SettingsUi.MakeButton("保存设置", "PrimaryButtonStyle", () =>
        {
            var enabled = enabledCheck.IsChecked == true;
            var enteredKey = keyBox.Password.Trim();
            var hasEffectiveKey = enteredKey.Length > 0 || !string.IsNullOrEmpty(config.ApiKeyProtected);
            if (enabled && !hasEffectiveKey)
            {
                SettingsUi.ShowStatus(status, theme, "启用联网搜索前请先填写 API Key。", isError: true);
                return;
            }

            try
            {
                var next = new SearchConfig
                {
                    Enabled = enabled,
                    Provider = (providerCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "tavily",
                    ApiKeyProtected = enteredKey.Length == 0
                        ? config.ApiKeyProtected
                        : host.Secrets.Protect(enteredKey),
                };
                host.Settings.SetSearchConfig(next);
                config = next;
                keyBox.Password = "";
                SettingsUi.ShowStatus(status, theme, "已保存联网搜索配置。", isError: false);
            }
            catch (Exception ex)
            {
                SettingsUi.ShowStatus(status, theme, "保存失败：" + ex.Message, isError: true);
            }
        });

        var clearKeyBtn = SettingsUi.MakeButton("清除密钥", "DangerButtonStyle", async () =>
        {
            if (string.IsNullOrEmpty(config.ApiKeyProtected))
            {
                SettingsUi.ShowStatus(status, theme, "当前没有已保存的密钥。", isError: false);
                return;
            }

            if (XamlRoot is null || !await host.Dialogs.ConfirmAsync(XamlRoot, "清除搜索密钥", "确定清除已保存的联网搜索 API Key 吗？", "清除", "取消", danger: true))
            {
                return;
            }

            try
            {
                var next = new SearchConfig
                {
                    Enabled = false,
                    Provider = config.Provider,
                    ApiKeyProtected = "",
                };
                host.Settings.SetSearchConfig(next);
                config = next;
                enabledCheck.IsChecked = false;
                keyBox.Password = "";
                SettingsUi.ShowStatus(status, theme, "已清除密钥并关闭联网搜索。", isError: false);
            }
            catch (Exception ex)
            {
                SettingsUi.ShowStatus(status, theme, "清除失败：" + ex.Message, isError: true);
            }
        }, status, theme);

        Content = SettingsUi.BuildPage(
            "联网搜索",
            "配置外部网页检索服务，仅在工作模式下按工具组开关启用。",
            theme,
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    enabledCheck,
                    SettingsUi.Field("搜索服务商", providerCombo, theme),
                    SettingsUi.Field("API Key", keyBox, theme),
                    SettingsUi.ActionBarWithStatus(status, saveBtn, clearKeyBtn),
                },
            }));
    }
}
