using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Data;

namespace Mochi.App.Features.Settings.Sections;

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
            var label = $"{server.Name} · {server.Transport}" + (server.Enabled ? "" : "（已停用）");
            var item = AppHelpers.BuildSettingsListItem(label);
            item.Tag = server.Id;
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
        if (config.Warnings is { Count: > 0 })
        {
            StatusBar.ShowMessage("读取配置时有警告：" + string.Join("；", config.Warnings), InfoBarSeverity.Warning);
        }
        else
        {
            StatusBar.IsOpen = false;
        }
    }

    private static List<string> ParseLines(string text)
        => text.Replace("\r", "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();

    private static Dictionary<string, string> ParsePairs(string text)
    {
        var map = new Dictionary<string, string>();
        foreach (var line in ParseLines(text))
        {
            var colon = line.IndexOf(':');
            var equals = line.IndexOf('=');
            var index = (colon > 0, equals > 0) switch
            {
                (true, true) => Math.Min(colon, equals),
                (true, false) => colon,
                (false, true) => equals,
                _ => -1,
            };

            if (index <= 0)
            {
                throw new ArgumentException("每行应为 Key: Value 或 Key=Value：" + line);
            }

            var key = line[..index].Trim();
            if (key.Length == 0)
            {
                throw new ArgumentException("键名不能为空：" + line);
            }

            map[key] = line[(index + 1)..].Trim();
        }

        return map;
    }

    private (string Name, string Transport, string? Command, List<string> Args, string? Url, Dictionary<string, string> Headers, Dictionary<string, string> Env, List<string> AutoAllow, bool Enabled) CollectFields()
    {
        var transport = TransportBox.SelectedIndex == 0 ? "stdio" : "http";
        var command = CommandBox.Text.Trim();
        var args = ParseLines(ArgsBox.Text);
        var url = UrlBox.Text.Trim();
        var headers = ParsePairs(HeadersBox.Text);
        var env = ParsePairs(EnvBox.Text);
        var autoAllow = ParseLines(AutoAllowBox.Text);
        var enabled = EnabledBox.IsChecked == true;
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("名称不能为空。");
        }

        if (transport == "http" && (url.Length == 0 || !Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https")))
        {
            throw new ArgumentException("HTTP 服务 URL 必须是有效的 http:// 或 https:// 地址。");
        }

        return (name, transport, command, args, url, headers, env, autoAllow, enabled);
    }

    private void SetActionsEnabled(bool enabled)
    {
        SaveButton.IsEnabled = enabled;
        DeleteButton.IsEnabled = enabled;
        ImportButton.IsEnabled = enabled;
        RefreshButton.IsEnabled = enabled;
        NewButton.IsEnabled = enabled;
    }

    private async Task<(string Message, InfoBarSeverity Severity)> RefreshConnectionsAsync()
    {
        SetActionsEnabled(false);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await _services.RefreshMcpAsync(timeout.Token);
            var errors = _services.Mcp.Errors;
            var summary = $"已连接 {_services.Mcp.Tools.Count} 个 MCP 工具。" + (errors.Count == 0 ? "" : " 失败：" + string.Join("；", errors));
            return (summary, errors.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (OperationCanceledException)
        {
            return ("刷新 MCP 连接超时（30 秒）。", InfoBarSeverity.Warning);
        }
        catch (Exception exception)
        {
            return ("刷新 MCP 连接失败：" + exception.Message, InfoBarSeverity.Error);
        }
        finally
        {
            SetActionsEnabled(true);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var fields = CollectFields();
            if (_editingId is null)
            {
                var created = _services.McpServers.Add(fields.Name, fields.Transport, fields.Command, fields.Args, fields.Url, fields.Headers, fields.Env, fields.Enabled, fields.AutoAllow);
                _editingId = created.Id;
            }
            else if (_services.McpServers.Get(_editingId) is null)
            {
                BeginNew();
                RefreshList();
                StatusBar.ShowMessage("这条 MCP 服务已经不存在。", InfoBarSeverity.Warning);
                return;
            }
            else
            {
                _services.McpServers.Update(_editingId, fields.Name, fields.Transport, fields.Command, fields.Args, fields.Url, fields.Headers, fields.Env, fields.Enabled, fields.AutoAllow);
            }

            RefreshList(_editingId);
            FormTitle.Text = "编辑 MCP 服务";
            var (message, severity) = await RefreshConnectionsAsync();
            StatusBar.ShowMessage("已保存。" + message, severity);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => BeginNew();

    private void New_Click(object sender, RoutedEventArgs e) => BeginNew();

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingId is null)
        {
            StatusBar.ShowMessage("先选择或保存一个 MCP 服务。", InfoBarSeverity.Warning);
            return;
        }

        var existing = _services.McpServers.Get(_editingId);
        if (existing is null)
        {
            BeginNew();
            RefreshList();
            StatusBar.ShowMessage("这条 MCP 服务已经不存在。", InfoBarSeverity.Warning);
            return;
        }

        if (!await AppHelpers.ConfirmAsync(XamlRoot, "删除 MCP 服务", $"确定删除「{existing.Name}」吗？", "删除"))
        {
            return;
        }

        _services.McpServers.Delete(existing.Id);
        BeginNew();
        RefreshList();
        var (message, severity) = await RefreshConnectionsAsync();
        StatusBar.ShowMessage("已删除。" + message, severity);
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 220,
            MaxHeight = 360,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            PlaceholderText = "{\n  \"mcpServers\": {\n    \"files\": { \"command\": \"npx\", \"args\": [\"-y\", \"server-filesystem\", \".\"] },\n    \"remote\": { \"url\": \"https://example.com/mcp\", \"headers\": { \"Authorization\": \"Bearer ...\" } }\n  }\n}",
        };
        AutomationProperties.SetName(box, "MCP JSON");
        var dialog = new ContentDialog
        {
            Title = "导入 MCP JSON",
            Content = box,
            PrimaryButtonText = "导入",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await AppHelpers.SafeShowDialogAsync(dialog, XamlRoot) != ContentDialogResult.Primary)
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
            var (refreshMessage, refreshSeverity) = await RefreshConnectionsAsync();
            var message = $"已导入 {added} 个服务。" + refreshMessage + (errors.Count == 0 ? "" : " 问题：" + string.Join("；", errors));
            var severity = errors.Count > 0 ? InfoBarSeverity.Warning : refreshSeverity;
            StatusBar.ShowMessage(message, severity);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        var (message, severity) = await RefreshConnectionsAsync();
        StatusBar.ShowMessage(message, severity);
    }
}