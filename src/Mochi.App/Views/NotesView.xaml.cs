using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Data;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace Mochi.App.Views;

public sealed partial class NotesView : UserControl
{
    private readonly AppServices _services;
    private string? _editingId;
    private bool _suppressSelection;
    private bool _subscribed;
    private bool _loadingEditor;
    private bool _dirty;
    private bool _ignoreSelfChange;
    private bool _skipNextSearchReload;

    public NotesView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _services.Data.Changed += OnDataChanged;
            App.MainWindowClosing += SaveDraftOnClose;
            _subscribed = true;
        }

        Reload(_editingId);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_dirty)
        {
            AutoSaveDraft();
        }

        if (_subscribed)
        {
            _services.Data.Changed -= OnDataChanged;
            App.MainWindowClosing -= SaveDraftOnClose;
            _subscribed = false;
        }
    }

    private void SaveDraftOnClose()
    {
        if (_dirty && AutoSaveDraft())
        {
            Reload(_editingId);
        }
    }

    private void OnDataChanged(string kind)
    {
        if (!_subscribed || kind != "notes")
        {
            return;
        }

        if (_ignoreSelfChange)
        {
            _ignoreSelfChange = false;
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_dirty && !AutoSaveDraft())
            {
                return;
            }

            Reload(_editingId);
        });
    }

    private void Reload(string? preferId = null)
    {
        if (_dirty && !AutoSaveDraft())
        {
            return;
        }

        var query = SearchBox.Text.Trim();
        var notes = query.Length == 0 ? _services.Data.ListNotes() : _services.Data.SearchNotes(query);
        _suppressSelection = true;
        NotesList.Items.Clear();
        ListViewItem? selected = null;
        foreach (var note in notes)
        {
            var title = new TextBlock { Text = note.Title, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
            var time = DateTimeOffset.FromUnixTimeMilliseconds(note.UpdatedAt).ToLocalTime().ToString("MM-dd HH:mm");
            var meta = new TextBlock { Text = time + (string.IsNullOrWhiteSpace(note.Tags) ? "" : $" · {note.Tags}"), FontSize = 11, Opacity = 0.6 };
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(title);
            panel.Children.Add(meta);
            var item = new ListViewItem { Tag = note.Id, Content = panel };
            ToolTipService.SetToolTip(item, note.Title);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, note.Title);
            NotesList.Items.Add(item);
            if (note.Id == (preferId ?? _editingId))
            {
                selected = item;
            }
        }

        var isEmpty = NotesList.Items.Count == 0;
        EmptyText.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (isEmpty)
        {
            EmptyText.Text = query.Length == 0
                ? "还没有笔记。点「新建笔记」，或让助手从记录里整理。"
                : "没有找到匹配的笔记。";
        }

        if (selected is null && NotesList.Items.Count > 0)
        {
            selected = (ListViewItem)NotesList.Items[0];
        }

        NotesList.SelectedItem = selected;
        _suppressSelection = false;
        if (selected?.Tag is string id)
        {
            var note = _services.Data.GetNote(id);
            if (note is not null)
            {
                _editingId = id;
                LoadEditor(note);
            }
        }
        else if (query.Length == 0 || _editingId is null || _services.Data.GetNote(_editingId) is null)
        {
            BeginNew();
        }
    }

    private void LoadEditor(NoteRecord note)
    {
        _loadingEditor = true;
        try
        {
            TitleBox.Text = note.Title;
            TagsBox.Text = note.Tags ?? "";
            ContentBox.Text = note.ContentMd;
        }
        finally
        {
            _loadingEditor = false;
            _dirty = false;
        }
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loadingEditor)
        {
            _dirty = true;
        }
    }

    private void BeginNew()
    {
        _editingId = null;
        _suppressSelection = true;
        NotesList.SelectedItem = null;
        _suppressSelection = false;
        _loadingEditor = true;
        try
        {
            TitleBox.Text = "";
            TagsBox.Text = "";
            ContentBox.Text = "";
        }
        finally
        {
            _loadingEditor = false;
            _dirty = false;
        }

        StatusBar.IsOpen = false;
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty)
        {
            if (!AutoSaveDraft())
            {
                return;
            }

            if (SearchBox.Text.Length == 0)
            {
                Reload(null);
            }
        }

        if (SearchBox.Text.Length > 0)
        {
            _skipNextSearchReload = true;
            SearchBox.Text = "";
            Reload(null);
        }

        BeginNew();
    }

    private void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || NotesList.SelectedItem is not ListViewItem { Tag: string id })
        {
            return;
        }

        if (_dirty)
        {
            AutoSaveDraft();
            Reload(id);
            return;
        }

        var note = _services.Data.GetNote(id);
        if (note is null)
        {
            return;
        }

        _editingId = id;
        StatusBar.IsOpen = false;
        LoadEditor(note);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            title = "未命名笔记";
        }

        var content = ContentBox.Text;
        var tags = TagsBox.Text.Trim();
        try
        {
            string id;
            _ignoreSelfChange = true;
            try
            {
                if (_editingId is null)
                {
                    var note = _services.Data.AddNote(title, content, tags.Length == 0 ? null : tags);
                    id = note.Id;
                }
                else
                {
                    var note = _services.Data.GetNote(_editingId);
                    if (note is null)
                    {
                        BeginNew();
                        ShowStatus("这篇笔记已经不存在。", InfoBarSeverity.Warning);
                        return;
                    }

                    _services.Data.UpdateNote(note with { Title = title, ContentMd = content, Tags = tags.Length == 0 ? null : tags });
                    id = _editingId;
                }
            }
            finally
            {
                _ignoreSelfChange = false;
            }

            _editingId = id;
            _dirty = false;
            Reload(id);
            ShowStatus("已保存。");
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingId is null)
        {
            var hasDraft = !string.IsNullOrWhiteSpace(TitleBox.Text) || !string.IsNullOrWhiteSpace(TagsBox.Text) || !string.IsNullOrWhiteSpace(ContentBox.Text);
            if (!hasDraft)
            {
                ShowStatus("先选择一篇已保存的笔记。", InfoBarSeverity.Warning);
                return;
            }

            var discard = new ContentDialog
            {
                Title = "舍弃草稿",
                Content = "当前未保存的草稿将被清空。",
                PrimaryButtonText = "舍弃",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot,
            };
            DialogTheme.Apply(discard);
            if (await discard.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            BeginNew();
            ShowStatus("已舍弃草稿。");
            return;
        }

        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            title = "未命名笔记";
        }

        var dialog = new ContentDialog
        {
            Title = "删除笔记",
            Content = $"确定删除「{title}」吗？",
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

        _services.Data.DeleteNote(_editingId);
        _editingId = null;
        _dirty = false;
        Reload();
        ShowStatus("已删除。");
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedFileName = string.IsNullOrWhiteSpace(TitleBox.Text) ? "笔记" : TitleBox.Text.Trim(),
            };
            picker.FileTypeChoices.Add("Markdown 文档", new List<string> { ".md" });
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await FileIO.WriteTextAsync(file, ContentBox.Text, UnicodeEncoding.Utf8);
            ShowStatus("已导出到 " + file.Path);
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private bool AutoSaveDraft()
    {
        if (!_dirty)
        {
            return true;
        }

        var title = TitleBox.Text.Trim();
        var content = ContentBox.Text;
        var tags = TagsBox.Text.Trim();
        if (_editingId is null && title.Length == 0 && content.Trim().Length == 0 && tags.Length == 0)
        {
            _dirty = false;
            return true;
        }

        if (title.Length == 0)
        {
            title = "未命名笔记";
        }

        try
        {
            _ignoreSelfChange = true;
            try
            {
                if (_editingId is null)
                {
                    var created = _services.Data.AddNote(title, content, tags.Length == 0 ? null : tags);
                    _editingId = created.Id;
                }
                else
                {
                    var note = _services.Data.GetNote(_editingId);
                    if (note is null)
                    {
                        _dirty = false;
                        return true;
                    }

                    _services.Data.UpdateNote(note with { Title = title, ContentMd = content, Tags = tags.Length == 0 ? null : tags });
                }
            }
            finally
            {
                _ignoreSelfChange = false;
            }

            _dirty = false;
            return true;
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
            return false;
        }
    }

    private void ShowStatus(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = "";
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_skipNextSearchReload)
        {
            _skipNextSearchReload = false;
            return;
        }

        Reload(_editingId);
    }
}