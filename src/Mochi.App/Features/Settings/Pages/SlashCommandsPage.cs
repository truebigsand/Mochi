using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;

namespace Mochi.App.Features.Settings.Pages;

public sealed class SlashCommandsPage : UserControl
{
    private readonly AppHost _host;
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly TextBox _nameBox = new() { PlaceholderText = "例如 润色文字" };
    private readonly TextBox _descBox = new() { PlaceholderText = "说明文字" };
    private readonly TextBox _promptBox = new() { PlaceholderText = "展开后的完整提示词…", AcceptsReturn = true, Height = 84, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _statusText;
    private string? _editingId;

    public SlashCommandsPage(AppHost host)
    {
        _host = host;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(SettingsUi.Field("指令名（不含 /）", _nameBox, theme));
        form.Children.Add(SettingsUi.Field("简介", _descBox, theme));
        form.Children.Add(SettingsUi.Field("展开提示词", _promptBox, theme));
        form.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                SettingsUi.MakeButton("保存指令", "PrimaryButtonStyle", Save),
                SettingsUi.MakeButton("清空", "OutlineButtonStyle", ClearForm),
                _statusText,
            },
        });

        Content = SettingsUi.BuildPage(
            "斜杠指令",
            "在对话输入框中键入 / 调用这些预设指令；内置指令可修改提示词但不可重命名或删除。",
            theme,
            SettingsUi.Card(theme, _listPanel),
            SettingsUi.Card(theme, form));

        RefreshList();
    }

    private void RefreshList()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        foreach (var cmd in _host.SlashCommands.List())
        {
            var captured = cmd;
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = "/" + captured.Name + (captured.Builtin ? "（内置）" : ""), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    new TextBlock { Text = captured.Description, FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap },
                },
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(SettingsUi.MakeButton("编辑", "OutlineButtonStyle", () =>
            {
                _editingId = captured.Id;
                _nameBox.Text = captured.Name;
                _nameBox.IsEnabled = !captured.Builtin;
                _descBox.Text = captured.Description;
                _promptBox.Text = captured.Prompt;
            }));
            if (!captured.Builtin)
            {
                actions.Children.Add(SettingsUi.MakeButton("删除", "DangerButtonStyle", () =>
                {
                    _host.SlashCommands.Delete(captured.Id);
                    if (_editingId == captured.Id) ClearForm();
                    RefreshList();
                }));
            }

            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            _listPanel.Children.Add(new Border
            {
                Background = theme.Brush("MochiSurfaceAltBrush"),
                BorderBrush = theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10, 14, 10),
                Child = row,
            });
        }
    }

    private void ClearForm()
    {
        _editingId = null;
        _nameBox.IsEnabled = true;
        _nameBox.Text = "";
        _descBox.Text = "";
        _promptBox.Text = "";
    }

    private void Save()
    {
        try
        {
            if (_editingId is null)
            {
                _host.SlashCommands.Add(_nameBox.Text, _descBox.Text, _promptBox.Text);
                ShowStatus("已新增指令。", false);
            }
            else if (_host.SlashCommands.Get(_editingId) is { } current)
            {
                _host.SlashCommands.Update(current with
                {
                    Name = current.Builtin ? current.Name : _nameBox.Text,
                    Description = _descBox.Text,
                    Prompt = _promptBox.Text,
                });
                ShowStatus("已更新指令。", false);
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
