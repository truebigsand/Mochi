using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Daily;

public sealed partial class NotesView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private NoteItem? _current;
    private bool _dirty;
    private bool _suppressChange;

    public NotesView(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        InitializeComponent();
        Refresh();
    }

    public void Refresh()
    {
        var items = QueryNotes();
        NotesListPanel.Children.Clear();

        if (items.Count == 0)
        {
            NotesListPanel.Children.Add(new TextBlock
            {
                Text = "还没有笔记。",
                FontSize = 12.5,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(6, 14, 0, 0),
            });
            UpdateEditorEnabled();
            return;
        }

        if (_current is null || items.All(n => n.Id != _current.Id))
        {
            LoadIntoEditor(items[0]);
        }

        foreach (var note in items)
        {
            var captured = note;
            var isSelected = _current?.Id == captured.Id;
            var preview = captured.BodyMd.ReplaceLineEndings(" ").Trim();
            if (preview.Length > 42) preview = preview[..42] + "…";

            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = isSelected ? _host.Theme.Brush("MochiSurfaceHoverBrush") : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderBrush = isSelected ? _host.Theme.Brush("MochiBorderStrongBrush") : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Content = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = captured.Title,
                            FontSize = 13,
                            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            Foreground = _host.Theme.Brush("MochiTextBrush"),
                        },
                        new TextBlock
                        {
                            Text = string.IsNullOrWhiteSpace(preview) ? AppUtilities.FormatRelativeTime(captured.UpdatedAt) : preview,
                            FontSize = 11.5,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                        },
                    },
                },
            };
            btn.Click += async (_, _) =>
            {
                if (!await ConfirmDiscardIfDirtyAsync()) return;
                LoadIntoEditor(captured);
                Refresh();
            };
            NotesListPanel.Children.Add(btn);
        }

        UpdateEditorEnabled();
    }

    private List<NoteItem> QueryNotes()
    {
        var query = SearchBox.Text.Trim();
        return query.Length == 0 ? _host.Notes.List() : _host.Notes.Search(query);
    }

    private void LoadIntoEditor(NoteItem? note)
    {
        _current = note;
        _suppressChange = true;
        TitleBox.Text = note?.Title ?? "";
        TagsBox.Text = note?.Tags ?? "";
        BodyBox.Text = note?.BodyMd ?? "";
        _suppressChange = false;
        SetDirty(false);
        EditorMetaText.Text = note is null
            ? "选择或新建一篇笔记"
            : $"更新于 {AppUtilities.FormatRelativeTime(note.UpdatedAt)}";
        UpdateEditorEnabled();
    }

    private void UpdateEditorEnabled()
    {
        var hasNote = _current is not null;
        TitleBox.IsEnabled = hasNote;
        TagsBox.IsEnabled = hasNote;
        BodyBox.IsEnabled = hasNote;
        SaveButton.IsEnabled = hasNote;
        ExportButton.IsEnabled = hasNote;
        DeleteButton.IsEnabled = hasNote;
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        DirtyDot.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task<bool> ConfirmDiscardIfDirtyAsync()
    {
        if (!_dirty || XamlRoot is null) return true;
        return await _host.Dialogs.ConfirmAsync(XamlRoot, "放弃未保存改动？", "当前笔记有未保存的编辑内容，切换将丢失改动。", "放弃改动", "继续编辑", danger: true);
    }

    private void SaveCurrent()
    {
        if (_current is null) return;
        var updated = _current with
        {
            Title = string.IsNullOrWhiteSpace(TitleBox.Text) ? "无标题笔记" : TitleBox.Text.Trim(),
            Tags = TagsBox.Text.Trim(),
            BodyMd = BodyBox.Text,
        };
        _host.Notes.Update(updated);
        _current = _host.Notes.Get(updated.Id);
        SetDirty(false);
        EditorMetaText.Text = "已保存 · 刚刚";
        _host.Events.Publish(new DataChangedEvent("notes"));
        Refresh();
    }

    private async void OnNewNoteClicked(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscardIfDirtyAsync()) return;
        var created = _host.Notes.Add("新笔记", "");
        _host.Events.Publish(new DataChangedEvent("notes"));
        LoadIntoEditor(created);
        Refresh();
        TitleBox.SelectAll();
        TitleBox.Focus(FocusState.Programmatic);
    }

    private void OnSaveClicked(object sender, RoutedEventArgs e) => SaveCurrent();

    private void OnSaveAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SaveCurrent();
    }

    private async void OnExportClicked(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        var path = await _host.Dialogs.PickSaveFileAsync(_ownerWindow, TitleBox.Text.Trim() + ".md", "Markdown 文件", ".md");
        if (path is null) return;
        var md = $"# {TitleBox.Text.Trim()}\n\n{BodyBox.Text}\n";
        await File.WriteAllTextAsync(path, md);
        EditorMetaText.Text = "已导出到 " + Path.GetFileName(path);
    }

    private async void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_current is null || XamlRoot is null) return;
        if (!await _host.Dialogs.ConfirmAsync(XamlRoot, "删除笔记", $"确定删除「{_current.Title}」吗？", "删除", "取消", danger: true))
        {
            return;
        }

        _host.Notes.Delete(_current.Id);
        _current = null;
        SetDirty(false);
        _host.Events.Publish(new DataChangedEvent("notes"));
        LoadIntoEditor(null);
        Refresh();
    }

    private void OnEditorChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressChange || _current is null) return;
        SetDirty(true);
        EditorMetaText.Text = "有未保存更改";
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Refresh();
}
