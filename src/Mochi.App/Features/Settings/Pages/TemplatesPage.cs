using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Mochi.App.Features.Settings.Pages;

public sealed class TemplatesPage : UserControl, IDisposable
{
    private readonly AppHost _host;
    private readonly TemplatesPageViewModel _vm;
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly TextBox _nameBox = new() { PlaceholderText = "例如 资料调研" };
    private readonly TextBox _descBox = new() { PlaceholderText = "简短描述子代理职责" };
    private readonly TextBox _instBox = new() { PlaceholderText = "子代理系统指令…", AcceptsReturn = true, Height = 96, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _providerCombo = new() { Width = 260 };
    private readonly TextBlock _statusText;

    public TemplatesPage(AppHost host)
    {
        _host = host;
        _vm = new TemplatesPageViewModel(host.Templates, host.Providers);
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);

        PopulateProviderCombo();

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(SettingsUi.Field("模板名称", _nameBox, theme));
        form.Children.Add(SettingsUi.Field("描述", _descBox, theme));
        form.Children.Add(SettingsUi.Field("专属模型（可选）", _providerCombo, theme, "未指定时跟随主对话当前模型。"));
        form.Children.Add(SettingsUi.Field("系统指令", _instBox, theme));
        form.Children.Add(SettingsUi.ActionBarWithStatus(
            _statusText,
            SettingsUi.MakeButton("保存模板", "PrimaryButtonStyle", Save),
            SettingsUi.MakeButton("清空表单", "OutlineButtonStyle", ClearForm)));

        Content = SettingsUi.BuildPage(
            "子代理模板",
            "工作模式下的后台子代理模板，支持为单个模板指定不同模型提供方。",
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
        if (e.PropertyName is nameof(TemplatesPageViewModel.StatusMessage) or nameof(TemplatesPageViewModel.StatusIsError))
        {
            SettingsUi.ShowStatus(_statusText, _host.Theme, _vm.StatusMessage, _vm.StatusIsError);
        }
    }

    private void PopulateProviderCombo(string? selectedId = null)
    {
        _providerCombo.Items.Clear();
        _providerCombo.Items.Add(new ComboBoxItem { Content = "跟随主对话模型", Tag = "" });
        var idx = 0;
        var selectedIndex = 0;
        foreach (var p in _vm.ListProviders())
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
        var list = _vm.ListTemplates();
        if (list.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock { Text = "暂无子代理模板。", FontSize = 13, Foreground = theme.Brush("MochiTextMutedBrush") });
            return;
        }

        foreach (var tpl in list)
        {
            var captured = tpl;
            var providerLabel = captured.ProviderId is not null && _vm.GetProvider(captured.ProviderId) is { } p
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
                    new TextBlock { Text = captured.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    new TextBlock { Text = $"{captured.Description} · {providerLabel}", FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap },
                },
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(SettingsUi.MakeButton("编辑", "OutlineButtonStyle", () =>
            {
                _vm.EditingId = captured.Id;
                _nameBox.Text = captured.Name;
                _descBox.Text = captured.Description;
                _instBox.Text = captured.Instructions;
                PopulateProviderCombo(captured.ProviderId);
                _vm.SetStatus($"正在编辑：{captured.Name}", isError: false);
            }));
            actions.Children.Add(SettingsUi.MakeButton("删除", "DangerButtonStyle", async () =>
            {
                if (XamlRoot is null || !await _host.Dialogs.ConfirmAsync(XamlRoot, "删除子代理模板", $"确定删除「{captured.Name}」吗？", "删除", "取消", danger: true))
                {
                    return;
                }

                var wasEditingThis = _vm.EditingId == captured.Id;
                _vm.Delete(captured.Id);
                if (wasEditingThis) ClearForm();
                RefreshList();
            }, _statusText, theme));
            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            _listPanel.Children.Add(SettingsUi.ListItemCard(theme, row, 14, 10));
        }
    }

    private void ClearForm()
    {
        _vm.EditingId = null;
        _nameBox.Text = "";
        _descBox.Text = "";
        _instBox.Text = "";
        PopulateProviderCombo();
        _vm.SetStatus("", isError: false);
    }

    private void Save()
    {
        var rawProv = (_providerCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        if (_vm.TrySave(_nameBox.Text, _descBox.Text, _instBox.Text, rawProv))
        {
            ClearForm();
            RefreshList();
        }
    }
}
