using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;

namespace Mochi.App.Views;

public sealed partial class SettingsView : UserControl
{
    private readonly AppServices _services;
    private readonly Action _goBack;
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
        foreach (var (title, key) in new[]
        {
            ("模型配置", "models"),
            ("联网搜索", "search"),
            ("MCP 服务", "mcp"),
            ("子代理模板", "templates"),
            ("斜杠命令", "slash"),
            ("文件、技能与遥测", "general"),
            ("工具权限", "tools"),
            ("桌宠、快捷键与启动", "petstartup"),
            ("数据", "data"),
        })
        {
            SectionList.Items.Add(new ListViewItem { Tag = key, Content = new TextBlock { Text = title } });
        }

        SectionList.SelectionChanged += SectionList_SelectionChanged;
        SectionList.SelectedIndex = 0;
    }

    private void SectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionList.SelectedItem is not ListViewItem { Tag: string key })
        {
            return;
        }

        SectionHost.Content = key switch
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
    }

    private void Back_Click(object sender, RoutedEventArgs e) => _goBack();
}