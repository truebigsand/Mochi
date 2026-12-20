using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Features.Settings.Sections;
using Mochi.App.Services;
using Mochi.Core.Data;

namespace Mochi.App.Features.Settings;

public sealed partial class SettingsView : UserControl
{
    private readonly AppServices _services;
    private readonly Action _goBack;
    private readonly Dictionary<string, UserControl> _sectionViews = new();
    private bool _initialized;

    public SettingsView(AppServices services, Action goBack)
    {
        _services = services;
        _goBack = goBack;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        foreach (var (title, key, glyph, topGap) in new[]
        {
            ("模型配置", "models", "\uE950", 0d),
            ("联网搜索", "search", "\uE721", 0d),
            ("MCP 服务", "mcp", "\uE968", 0d),
            ("子代理模板", "templates", "\uE71D", 0d),
            ("斜杠命令", "slash", "\uE8FD", 0d),
            ("文件、技能与遥测", "general", "\uE8B7", 10d),
            ("工具权限", "tools", "\uE72E", 0d),
            ("桌宠、快捷键与启动", "petstartup", "\uE7F4", 10d),
            ("数据", "data", "\uE821", 0d),
        })
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new FontIcon
            {
                Glyph = glyph,
                FontSize = 14,
                Opacity = 0.78,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var text = new TextBlock { Text = title, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var item = new ListViewItem
            {
                Tag = key,
                Content = row,
                Margin = new Thickness(0, topGap + 2, 0, 2),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, title);
            SectionList.Items.Add(item);
        }

        SectionList.SelectionChanged += SectionList_SelectionChanged;
        var saved = _services.Settings.Get(SettingKeys.SettingsSection, "models");
        var index = 0;
        for (var i = 0; i < SectionList.Items.Count; i++)
        {
            if (SectionList.Items[i] is ListViewItem { Tag: string key } && key == saved)
            {
                index = i;
                break;
            }
        }

        SectionList.SelectedIndex = index;
    }

    private void SectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionList.SelectedItem is not ListViewItem { Tag: string key })
        {
            return;
        }

        _services.Settings.Set(SettingKeys.SettingsSection, key);
        if (!_sectionViews.TryGetValue(key, out var view))
        {
            view = key switch
            {
                "models" => new ModelsSettingsView(_services),
                "search" => new SearchSettingsView(_services),
                "mcp" => new McpSettingsView(_services),
                "templates" => new TemplatesSettingsView(_services),
                "slash" => new SlashSettingsView(_services),
                "general" => new GeneralSettingsView(_services),
                "tools" => new ToolPoliciesSettingsView(_services),
                "petstartup" => new PetStartupSettingsView(_services),
                "data" => new DataSettingsView(_services),
                _ => null,
            };
            if (view is not null)
            {
                _sectionViews[key] = view;
            }
        }

        SectionHost.Content = view;
    }

    private void Back_Click(object sender, RoutedEventArgs e) => _goBack();
}