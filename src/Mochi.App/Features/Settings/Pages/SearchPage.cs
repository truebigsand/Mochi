using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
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
            var next = new SearchConfig
            {
                Enabled = enabledCheck.IsChecked == true,
                Provider = (providerCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "tavily",
                ApiKeyProtected = string.IsNullOrEmpty(keyBox.Password)
                    ? config.ApiKeyProtected
                    : host.Secrets.Protect(keyBox.Password),
            };
            host.Settings.SetSearchConfig(next);
            config = next;
            keyBox.Password = "";
            status.Text = "已保存联网搜索配置。";
            status.Foreground = theme.Brush("MochiSuccessBrush");
        });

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
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { saveBtn, status } },
                },
            }));
    }
}
