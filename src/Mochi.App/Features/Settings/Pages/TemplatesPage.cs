using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Settings.Pages;

public sealed class TemplatesPage : UserControl
{
    private readonly AppHost _host;
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly TextBox _nameBox = new() { PlaceholderText = "例如 资料调研" };
    private readonly TextBox _descBox = new() { PlaceholderText = "简短描述子代理职责" };
    private readonly TextBox _instBox = new() { PlaceholderText = "子代理系统指令…", AcceptsReturn = true, Height = 96, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _providerCombo = new() { Width = 260 };
    private readonly TextBlock _statusText;
    private string? _editingId;

    public TemplatesPage(AppHost host)
    {
        _host = host;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);

        PopulateProviderCombo();

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(SettingsUi.Field("模板名称", _nameBox, theme));
        form.Children.Add(SettingsUi.Field("描述", _descBox, theme));
        form.Children.Add(SettingsUi.Field("专属模型（可选）", _providerCombo, theme, "未指定时跟随主对话当前模型。"));
        form.Children.Add(SettingsUi.Field("系统指令", _instBox, theme));
        form.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                SettingsUi.MakeButton("保存模板", "PrimaryButtonStyle", Save),
                SettingsUi.MakeButton("清空表单", "OutlineButtonStyle", ClearForm),
                _statusText,
            },
        });

        Content = SettingsUi.BuildPage(
            "子代理模板",
            "工作模式下的后台子代理模板，支持为单个模板指定不同模型提供方。",
            theme,
            SettingsUi.Card(theme, _listPanel),
            SettingsUi.Card(theme, form));

        RefreshList();
    }

    private void PopulateProviderCombo(string? selectedId = null)
    {
        _providerCombo.Items.Clear();
        _providerCombo.Items.Add(new ComboBoxItem { Content = "跟随主对话模型", Tag = "" });
        var idx = 0;
        var selectedIndex = 0;
        foreach (var p in _host.Providers.List())
        {
            idx++;
            _providerCombo.Items.Add(new ComboBoxItem { Content = $"{p.Name} · {p.Model}", Tag = p.Id });
            if (p.Id == selectedId) selectedIndex = idx;
        }

        _providerCombo.SelectedIndex = selectedIndex;
    }

    private void RefreshList()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        var list = _host.Templates.List();
        if (list.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock { Text = "暂无子代理模板。", FontSize = 12.5, Foreground = theme.Brush("MochiTextMutedBrush") });
            return;
        }

        foreach (var tpl in list)
        {
            var captured = tpl;
            var providerLabel = captured.ProviderId is not null && _host.Providers.Get(captured.ProviderId) is { } p
                ? $"模型覆盖：{p.Name}"
                : "跟随主对话模型";

            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = captured.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    new TextBlock { Text = $"{captured.Description} · {providerLabel}", FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap },
                },
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(SettingsUi.MakeButton("编辑", "OutlineButtonStyle", () =>
            {
                _editingId = captured.Id;
                _nameBox.Text = captured.Name;
                _descBox.Text = captured.Description;
                _instBox.Text = captured.Instructions;
                PopulateProviderCombo(captured.ProviderId);
            }));
            actions.Children.Add(SettingsUi.MakeButton("删除", "DangerButtonStyle", () =>
            {
                _host.Templates.Delete(captured.Id);
                if (_editingId == captured.Id) ClearForm();
                RefreshList();
            }));
            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            _listPanel.Children.Add(new Border
            {
                Background = theme.Brush("MochiSurfaceAltBrush"),
                BorderBrush = theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Child = row,
            });
        }
    }

    private void ClearForm()
    {
        _editingId = null;
        _nameBox.Text = "";
        _descBox.Text = "";
        _instBox.Text = "";
        PopulateProviderCombo();
    }

    private void Save()
    {
        var rawProv = (_providerCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        var providerId = string.IsNullOrWhiteSpace(rawProv) ? null : rawProv;
        try
        {
            if (_editingId is null)
            {
                _host.Templates.Add(_nameBox.Text, _descBox.Text, _instBox.Text, providerId);
                ShowStatus("已新增模板。", false);
            }
            else if (_host.Templates.Get(_editingId) is { } current)
            {
                _host.Templates.Update(current with
                {
                    Name = _nameBox.Text,
                    Description = _descBox.Text,
                    Instructions = _instBox.Text,
                    ProviderId = providerId,
                });
                ShowStatus("已更新模板。", false);
            }

            ClearForm();
            RefreshList();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private void ShowStatus(string text, bool isError)
    {
        _statusText.Text = text;
        _statusText.Foreground = _host.Theme.Brush(isError ? "MochiDangerBrush" : "MochiSuccessBrush");
    }
}
