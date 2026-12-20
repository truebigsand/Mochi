using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;

namespace Mochi.App.Features.Settings.Sections;

public sealed partial class SlashSettingsView : UserControl
{
    private readonly AppServices _services;
    private string? _editingId;
    private bool _editingBuiltin;
    private bool _suppressSelection;
    private bool _initialized;

    public SlashSettingsView(AppServices services)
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
            if (CommandsList.Items.Count == 0)
            {
                BeginNew();
            }
            else
            {
                CommandsList.SelectedIndex = 0;
            }
        };
    }

    private void RefreshList(string? selectId = null)
    {
        _suppressSelection = true;
        CommandsList.Items.Clear();
        ListViewItem? selected = null;
        foreach (var command in _services.SlashCommands.List())
        {
            var label = command.Name + (command.Builtin ? " · 内置" : "");
            var item = AppHelpers.BuildSettingsListItem(label);
            item.Tag = command.Id;
            CommandsList.Items.Add(item);
            if (command.Id == selectId)
            {
                selected = item;
            }
        }

        CommandsList.SelectedItem = selected;
        _suppressSelection = false;
        EmptyText.Visibility = CommandsList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BeginNew()
    {
        _editingId = null;
        _editingBuiltin = false;
        FormTitle.Text = "新建斜杠命令";
        NameBox.Text = "";
        NameBox.IsEnabled = true;
        DescriptionBox.Text = "";
        PromptBox.Text = "";
        DeleteButton.IsEnabled = false;
        StatusBar.IsOpen = false;
        _suppressSelection = true;
        CommandsList.SelectedItem = null;
        _suppressSelection = false;
    }

    private void CommandsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || CommandsList.SelectedItem is not ListViewItem { Tag: string id })
        {
            return;
        }

        var command = _services.SlashCommands.Get(id);
        if (command is null)
        {
            return;
        }

        _editingId = id;
        _editingBuiltin = command.Builtin;
        FormTitle.Text = command.Builtin ? "编辑内置命令" : "编辑斜杠命令";
        NameBox.Text = command.Name;
        NameBox.IsEnabled = !command.Builtin;
        DescriptionBox.Text = command.Description;
        PromptBox.Text = command.Prompt;
        DeleteButton.IsEnabled = !command.Builtin;
        StatusBar.IsOpen = false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var prompt = PromptBox.Text.Trim();
        if (name.Length == 0 || prompt.Length == 0)
        {
            StatusBar.ShowMessage("名称和提示词都需要填写。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            if (_editingId is null)
            {
                var created = _services.SlashCommands.Add(name, DescriptionBox.Text, prompt);
                _editingId = created.Id;
                _editingBuiltin = created.Builtin;
            }
            else
            {
                var existing = _services.SlashCommands.Get(_editingId);
                if (existing is null)
                {
                    BeginNew();
                    RefreshList();
                    StatusBar.ShowMessage("这条命令已经不存在。", InfoBarSeverity.Warning);
                    return;
                }

                var finalName = existing.Builtin ? existing.Name : name;
                _services.SlashCommands.Update(existing with { Name = finalName, Description = DescriptionBox.Text.Trim(), Prompt = prompt });
                NameBox.Text = finalName;
                NameBox.IsEnabled = !existing.Builtin;
                _editingBuiltin = existing.Builtin;
            }

            RefreshList(_editingId);
            DeleteButton.IsEnabled = !_editingBuiltin;
            FormTitle.Text = _editingBuiltin ? "编辑内置命令" : "编辑斜杠命令";
            StatusBar.ShowMessage("已保存。", InfoBarSeverity.Success);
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
        if (_editingId is null || _editingBuiltin)
        {
            StatusBar.ShowMessage("内置命令不能删除，可以修改其描述或提示词。", InfoBarSeverity.Warning);
            return;
        }

        var existing = _services.SlashCommands.Get(_editingId);
        if (existing is null)
        {
            BeginNew();
            RefreshList();
            StatusBar.ShowMessage("这条命令已经不存在。", InfoBarSeverity.Warning);
            return;
        }

        if (existing.Builtin)
        {
            StatusBar.ShowMessage("内置命令不能删除，可以修改其描述或提示词。", InfoBarSeverity.Warning);
            return;
        }

        if (!await AppHelpers.ConfirmAsync(XamlRoot, "删除斜杠命令", $"确定删除「{existing.Name}」吗？", "删除"))
        {
            return;
        }

        _services.SlashCommands.Delete(existing.Id);
        BeginNew();
        RefreshList();
        StatusBar.ShowMessage("已删除。", InfoBarSeverity.Success);
    }
}
