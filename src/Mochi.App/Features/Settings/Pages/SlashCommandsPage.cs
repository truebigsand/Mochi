using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Mochi.App.Features.Settings.Pages;

public sealed class SlashCommandsPage : UserControl, IDisposable
{
    private readonly AppHost _host;
    private readonly SlashCommandsPageViewModel _vm;
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly TextBox _nameBox = new() { PlaceholderText = "例如 润色文字" };
    private readonly TextBox _descBox = new() { PlaceholderText = "说明文字" };
    private readonly TextBox _promptBox = new() { PlaceholderText = "展开后的完整提示词…", AcceptsReturn = true, Height = 84, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _statusText;

    public SlashCommandsPage(AppHost host)
    {
        _host = host;
        _vm = new SlashCommandsPageViewModel(host.SlashCommands);
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(SettingsUi.Field("指令名（不含 /）", _nameBox, theme));
        form.Children.Add(SettingsUi.Field("简介", _descBox, theme));
        form.Children.Add(SettingsUi.Field("展开提示词", _promptBox, theme));
        form.Children.Add(SettingsUi.ActionBarWithStatus(
            _statusText,
            SettingsUi.MakeButton("保存指令", "PrimaryButtonStyle", Save),
            SettingsUi.MakeButton("清空", "OutlineButtonStyle", ClearForm)));

        Content = SettingsUi.BuildPage(
            "斜杠指令",
            "在对话输入框中键入 / 调用这些预设指令；内置指令可修改提示词但不可重命名或删除。",
            theme,
            SettingsUi.Card(theme, _listPanel),
            SettingsUi.Card(theme, form));

        RefreshList();
    }

    public void Dispose()
    {
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Dispose();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SlashCommandsPageViewModel.StatusMessage) or nameof(SlashCommandsPageViewModel.StatusIsError))
        {
            SettingsUi.ShowStatus(_statusText, _host.Theme, _vm.StatusMessage, _vm.StatusIsError);
        }
    }

    private void RefreshList()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        foreach (var cmd in _vm.ListCommands())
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
                _vm.EditingId = captured.Id;
                _nameBox.Text = captured.Name;
                _nameBox.IsEnabled = !captured.Builtin;
                _descBox.Text = captured.Description;
                _promptBox.Text = captured.Prompt;
                _vm.SetStatus($"正在编辑：/{captured.Name}", isError: false);
            }));
            if (!captured.Builtin)
            {
                actions.Children.Add(SettingsUi.MakeButton("删除", "DangerButtonStyle", async () =>
                {
                    if (XamlRoot is null || !await _host.Dialogs.ConfirmAsync(XamlRoot, "删除斜杠指令", $"确定删除「/{captured.Name}」吗？", "删除", "取消", danger: true))
                    {
                        return;
                    }

                    var wasEditingThis = _vm.EditingId == captured.Id;
                    _vm.Delete(captured.Id);
                    if (wasEditingThis) ClearForm();
                    RefreshList();
                }, _statusText, theme));
            }

            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            _listPanel.Children.Add(SettingsUi.ListItemCard(theme, row, 14, 10));
        }
    }

    private void ClearForm()
    {
        _vm.EditingId = null;
        _nameBox.IsEnabled = true;
        _nameBox.Text = "";
        _descBox.Text = "";
        _promptBox.Text = "";
        _vm.SetStatus("", isError: false);
    }

    private void Save()
    {
        if (_vm.TrySave(_nameBox.Text, _descBox.Text, _promptBox.Text))
        {
            ClearForm();
            RefreshList();
        }
    }
}
