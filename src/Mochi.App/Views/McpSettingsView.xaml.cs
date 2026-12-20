using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Data;

namespace Mochi.App.Views;

public sealed partial class McpSettingsView : UserControl
{
    private readonly AppServices _services;
    private string? _editingId;
    private bool _suppressSelection;
    private bool _initialized;

    public McpSettingsView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            RefreshList();
            if (ServersList.Items.Count == 0)
            {
                BeginNew();
            }
            else
            {
                ServersList.SelectedIndex = 0;
            }
        };
    }

    private void RefreshList(string? selectId = null)
    {
        _suppressSelection = true;
        ServersList.Items.Clear();
        ListViewItem? selected = null;
        foreach (var server in _services.McpServers.List())
        {
            var item = new ListViewItem
            {
                Tag = server.Id,
                Content = new TextBlock { Text = $"{server.Name} · {server.Transport}" + (server.Enabled ? "" : "（已停用）"), TextTrimming = TextTrimming.CharacterEllipsis },
            };
            var label = item.Content is TextBlock tb ? tb.Text : "";
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, label);
            ToolTipService.SetToolTip(item, label);
            ServersList.Items.Add(item);
            if (server.Id == selectId)
            {
                selected = item;
            }
        }

        ServersList.SelectedItem = selected;
        _suppressSelection = false;
        EmptyText.Visibility = ServersList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BeginNew()
    {
        _editingId = null;
        FormTitle.Text = "新建 MCP 服务";
        NameBox.Text = "";
        TransportBox.SelectedIndex = 0;
        CommandBox.Text = "";
        ArgsBox.Text = "";
        UrlBox.Text = "";
        HeadersBox.Text = "";
        EnvBox.Text = "";
        AutoAllowBox.Text = "";
        EnabledBox.IsChecked = true;
        StatusBar.IsOpen = false;
        _suppressSelection = true;
        ServersList.SelectedItem = null;
        _suppressSelection = false;
    }

    private void ServersList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || ServersList.SelectedItem is not ListViewItem { Tag: string id })
        {
            return;
        }

        var record = _services.McpServers.Get(id);
        if (record is null)
        {
            return;
        }

        var config = _services.McpServers.Resolve(record);
        _editingId = id;
        FormTitle.Text = "编辑 MCP 服务";
        NameBox.Text = config.Name;
        TransportBox.SelectedIndex = config.Transport == "stdio" ? 0 : 1;
        CommandBox.Text = config.Command ?? "";
        ArgsBox.Text = string.Join("\n", config.Args);
        UrlBox.Text = config.Url ?? "";
        HeadersBox.Text = string.Join("\n", config.Headers.Select(pair => $"{pair.Key}: {pair.Value}"));
        EnvBox.Text = string.Join("\n", config.Env.Select(pair => $"{pair.Key}: {pair.Value}"));
        AutoAllowBox.Text = string.Join("\n", config.AutoAllowTools);
        EnabledBox.IsChecked = config.Enabled;
        StatusBar.IsOpen = false;
    }

    private static List<string> ParseLines(string text)
        => text.Replace("\r", "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();

    private static Dictionary<string, string> ParsePairs(string text)
    {
        var map = new Dictionary<string, string>();
        foreach (var line in ParseLines(text))
        {
            var index = line.IndexOf(':');
            if (index <= 0)
            {
                index = line.IndexOf('=');
            }

            if (index <= 0)
            {
                throw new ArgumentException("每行应为 Key: Value 或 Key=Value：" + line);
            }

            map[line[..index].Trim()] = line[(index + 1)..].Trim();
        }

        return map;
    }

    private string? CollectFields(string? name, out string transport, out string? command, out List<string> args, out string? url, out Dictionary<string, string> headers, out Dictionary<string, string> env, out List<string> autoAllow, out bool enabled)
    {
        transport = TransportBox.SelectedIndex == 0 ? "stdio" : "http";
        command = CommandBox.Text.Trim();
        args = ParseLines(ArgsBox.Text);
        url = UrlBox.Text.Trim();
        headers = ParsePairs(HeadersBox.Text);
        env = ParsePairs(EnvBox.Text);
        autoAllow = ParseLines(AutoAllowBox.Text);
        enabled = EnabledBox.IsChecked == true;
        name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("名称不能为空。");
        }

        return name;
    }

    private void ShowStatus(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = "";
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private async Task RefreshConnectionsAsync()
    {
        await _services.RefreshMcpAsync();
        var errors = _services.Mcp.Errors;
        var summary = $"已连接 {_services.Mcp.Tools.Count} 个 MCP 工具。" + (errors.Count == 0 ? "" : " 失败：" + string.Join("；", errors));
        ShowStatus(summary, errors.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string transport;
            string? command;
            List<string> args;
            string? url;
            Dictionary<string, string> headers;
            Dictionary<string, string> env;
            List<string> autoAllow;
            bool enabled;
            var name = CollectFields(null, out transport, out command, out args, out url, out headers, out env, out autoAllow, out enabled);
            if (_editingId is null)
            {
                var created = _services.McpServers.Add(name ?? "", transport, command, args, url, headers, env, enabled, autoAllow);
                _editingId = created.Id;
            }
            else
            {
                _services.McpServers.Update(_editingId, name ?? "", transport, command, args, url, headers, env, enabled, autoAllow);
            }

            RefreshList(_editingId);
            FormTitle.Text = "编辑 MCP 服务";
            await RefreshConnectionsAsync();
            ShowStatus("已保存。" + (StatusBar.Message ?? ""), StatusBar.Severity);
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => BeginNew();

    private void New_Click(object sender, RoutedEventArgs e) => BeginNew();

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingId is null)
        {
            ShowStatus("先选择或保存一个 MCP 服务。", InfoBarSeverity.Warning);
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "删除 MCP 服务",
            Content = $"确定删除「{NameBox.Text.Trim()}」吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _services.McpServers.Delete(_editingId);
        BeginNew();
        RefreshList();
        await RefreshConnectionsAsync();
        ShowStatus("已删除。" + (StatusBar.Message ?? ""), StatusBar.Severity);
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 220,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            PlaceholderText = "{\n  \"mcpServers\": {\n    \"files\": { \"command\": \"npx\", \"args\": [\"-y\", \"server-filesystem\", \".\"] },\n    \"remote\": { \"url\": \"https://example.com/mcp\", \"headers\": { \"Authorization\": \"Bearer ...\" } }\n  }\n}",
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "MCP JSON");
        var dialog = new ContentDialog
        {
            Title = "导入 MCP JSON",
            Content = box,
            PrimaryButtonText = "导入",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            var entries = McpJsonImporter.Parse(box.Text);
            var added = 0;
            var errors = new List<string>();
            foreach (var entry in entries)
            {
                try
                {
                    _services.McpServers.Add(entry.Name, entry.Transport, entry.Command, entry.Args, entry.Url, entry.Headers, entry.Env, entry.Enabled, entry.AutoAllowTools);
                    added++;
                }
                catch (Exception exception)
                {
                    errors.Add($"{entry.Name}：{exception.Message}");
                }
            }

            RefreshList();
            await RefreshConnectionsAsync();
            var message = $"已导入 {added} 个服务。" + (errors.Count == 0 ? "" : " 问题：" + string.Join("；", errors));
            ShowStatus(message, errors.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshConnectionsAsync();
}