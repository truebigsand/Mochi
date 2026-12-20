using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;

namespace Mochi.App.Features.Settings.Sections;

public sealed partial class TemplatesSettingsView : UserControl
{
    private readonly AppServices _services;
    private string? _editingId;
    private bool _suppressSelection;
    private bool _initialized;

    public TemplatesSettingsView(AppServices services)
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
            if (TemplatesList.Items.Count == 0)
            {
                BeginNew();
            }
            else
            {
                TemplatesList.SelectedIndex = 0;
            }
        };
    }

    private void RefreshList(string? selectId = null)
    {
        _suppressSelection = true;
        TemplatesList.Items.Clear();
        ListViewItem? selected = null;
        foreach (var template in _services.Templates.List())
        {
            var item = AppHelpers.BuildSettingsListItem(template.Name);
            item.Tag = template.Id;
            TemplatesList.Items.Add(item);
            if (template.Id == selectId)
            {
                selected = item;
            }
        }

        TemplatesList.SelectedItem = selected;
        _suppressSelection = false;
        EmptyText.Visibility = TemplatesList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BeginNew()
    {
        _editingId = null;
        FormTitle.Text = "新建模板";
        NameBox.Text = "";
        DescriptionBox.Text = "";
        InstructionsBox.Text = "";
        StatusBar.IsOpen = false;
        _suppressSelection = true;
        TemplatesList.SelectedItem = null;
        _suppressSelection = false;
    }

    private void TemplatesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || TemplatesList.SelectedItem is not ListViewItem { Tag: string id })
        {
            return;
        }

        var template = _services.Templates.Get(id);
        if (template is null)
        {
            return;
        }

        _editingId = id;
        FormTitle.Text = "编辑模板";
        NameBox.Text = template.Name;
        DescriptionBox.Text = template.Description;
        InstructionsBox.Text = template.Instructions;
        StatusBar.IsOpen = false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_editingId is null)
            {
                var created = _services.Templates.Add(NameBox.Text, DescriptionBox.Text, InstructionsBox.Text);
                _editingId = created.Id;
            }
            else
            {
                var existing = _services.Templates.Get(_editingId);
                if (existing is null)
                {
                    BeginNew();
                    RefreshList();
                    StatusBar.ShowMessage("模板已经不存在。", InfoBarSeverity.Warning);
                    return;
                }

                _services.Templates.Update(existing with { Name = NameBox.Text.Trim(), Description = DescriptionBox.Text.Trim(), Instructions = InstructionsBox.Text.Trim() });
            }

            RefreshList(_editingId);
            FormTitle.Text = "编辑模板";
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
        if (_editingId is null)
        {
            StatusBar.ShowMessage("先选择或保存一个模板。", InfoBarSeverity.Warning);
            return;
        }

        var existing = _services.Templates.Get(_editingId);
        if (existing is null)
        {
            BeginNew();
            RefreshList();
            StatusBar.ShowMessage("模板已经不存在。", InfoBarSeverity.Warning);
            return;
        }

        if (!await AppHelpers.ConfirmAsync(XamlRoot, "删除模板", $"确定删除「{existing.Name}」吗？", "删除"))
        {
            return;
        }

        _services.Templates.Delete(existing.Id);
        BeginNew();
        RefreshList();
        StatusBar.ShowMessage("已删除。", InfoBarSeverity.Success);
    }
}
