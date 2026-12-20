using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Features.Chat;
using Mochi.App.Services;
using Mochi.Core.Data;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace Mochi.App.Features.Daily;

public sealed partial class NotesView : UserControl
{
    private readonly AppServices _services;
    private readonly DispatcherQueueTimer? _searchTimer;
    private string? _editingId;
    private long _lastLoadedUpdatedAt;
    private bool _suppressSelection;
    private volatile bool _subscribed;
    private bool _loadingEditor;
    private bool _dirty;
    private bool _skipNextSearchReload;
    private int _selfWriteCount;

    public NotesView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _searchTimer = DispatcherQueue?.CreateTimer();
        if (_searchTimer is not null)
        {
            _searchTimer.Interval = TimeSpan.FromMilliseconds(150);
            _searchTimer.IsRepeating = false;
            _searchTimer.Tick += (_, _) => Reload(_editingId, saveDraft: false);
        }

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void SelectNote(string noteId)
    {
        if (_dirty && !SaveCore(allowEmptyDraft: true, showFeedback: false))
        {
            return;
        }

        ClearSearch();
        Reload(noteId, saveDraft: false);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _services.Data.Changed += OnDataChanged;
            App.MainWindowClosing += SaveDraftOnClose;
            _subscribed = true;
        }

        Reload(_editingId, saveDraft: false);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _searchTimer?.Stop();
        if (_dirty)
        {
            SaveCore(allowEmptyDraft: true, showFeedback: false);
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
        if (!_dirty)
        {
            return;
        }

        var saved = SaveCore(allowEmptyDraft: true, showFeedback: false);
        var exiting = (Application.Current as App)?.IsExiting == true;
        if (saved && !exiting)
        {
            Reload(_editingId, saveDraft: false);
        }
    }

    private void OnDataChanged(string kind)
    {
        if (!_subscribed || kind != "notes" || Volatile.Read(ref _selfWriteCount) > 0)
        {
            return;
        }

        DispatcherQueue?.TryEnqueue(() =>
        {
            if (!_subscribed)
            {
                return;
            }

            if (_dirty && _editingId is not null)
            {
                var remote = _services.Data.GetNote(_editingId);
                if (remote is not null && remote.UpdatedAt > _lastLoadedUpdatedAt)
                {
                    StatusBar.ShowMessage("此笔记已在外部更新，请先保存或切换后查看最新内容。", InfoBarSeverity.Warning);
                    return;
                }
            }

            Reload(_editingId, saveDraft: false);
        });
    }

    private void ClearSearch()
    {
        if (SearchBox.Text.Length == 0)
        {
            return;
        }

        _skipNextSearchReload = true;
        SearchBox.Text = "";
    }

    private void Reload(string? preferId = null, bool saveDraft = true)
    {
        if (saveDraft && _dirty && !SaveCore(allowEmptyDraft: true, showFeedback: false))
        {
            return;
        }

        var query = SearchBox.Text.Trim();
        var notes = query.Length == 0 ? _services.Data.ListNotes() : _services.Data.SearchNotes(query);
        _suppressSelection = true;
        try
        {
            NotesList.Items.Clear();
            ListViewItem? selected = null;
            foreach (var note in notes)
            {
                var title = new TextBlock
                {
                    Text = note.Title,
                    FontSize = 14,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 220,
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                var time = AppHelpers.FormatShortTime(note.UpdatedAt);
                var meta = new TextBlock
                {
                    Text = time + (string.IsNullOrWhiteSpace(note.Tags) ? "" : $" · {note.Tags}"),
                    FontSize = 11,
                    Opacity = 0.6,
                };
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
            if (saveDraft || !_dirty)
            {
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
        }
        finally
        {
            _suppressSelection = false;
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
            _lastLoadedUpdatedAt = note.UpdatedAt;
        }
        finally
        {
            _loadingEditor = false;
            _dirty = false;
            UpdateDirtyHint();
            if (PreviewScroll.Visibility == Visibility.Visible)
            {
                PreviewMarkdown.SetMarkdown(string.IsNullOrWhiteSpace(ContentBox.Text) ? "*（正文为空）*" : ContentBox.Text);
            }
        }
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loadingEditor)
        {
            _dirty = true;
            UpdateDirtyHint();
        }
    }

    private void UpdateDirtyHint()
    {
        DirtyHintText.Text = _dirty
            ? "有未保存改动"
            : _editingId is not null ? "已保存" : "";
    }

    private void EditMode_Click(object sender, RoutedEventArgs e)
    {
        EditModeTab.IsChecked = true;
        PreviewModeTab.IsChecked = false;
        ContentBox.Visibility = Visibility.Visible;
        PreviewScroll.Visibility = Visibility.Collapsed;
    }

    private void PreviewMode_Click(object sender, RoutedEventArgs e)
    {
        EditModeTab.IsChecked = false;
        PreviewModeTab.IsChecked = true;
        ContentBox.Visibility = Visibility.Collapsed;
        PreviewScroll.Visibility = Visibility.Visible;
        PreviewMarkdown.SetMarkdown(string.IsNullOrWhiteSpace(ContentBox.Text) ? "*（正文为空）*" : ContentBox.Text);
    }

    private void BeginNew()
    {
        _editingId = null;
        _lastLoadedUpdatedAt = 0;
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
            UpdateDirtyHint();
            if (PreviewScroll.Visibility == Visibility.Visible)
            {
                PreviewMarkdown.SetMarkdown("*（正文为空）*");
            }
        }

        StatusBar.IsOpen = false;
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty && !SaveCore(allowEmptyDraft: true, showFeedback: false))
        {
            return;
        }

        if (SearchBox.Text.Length > 0)
        {
            ClearSearch();
        }

        Reload(null, saveDraft: false);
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
            if (!SaveCore(allowEmptyDraft: true, showFeedback: false))
            {
                _suppressSelection = true;
                NotesList.SelectedItem = NotesList.Items.OfType<ListViewItem>().FirstOrDefault(item => item.Tag as string == _editingId);
                _suppressSelection = false;
                return;
            }

            Reload(id, saveDraft: false);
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
        if (SaveCore(allowEmptyDraft: false, showFeedback: true))
        {
            Reload(_editingId, saveDraft: false);
        }
    }

    private bool SaveCore(bool allowEmptyDraft, bool showFeedback)
    {
        if (allowEmptyDraft && !_dirty)
        {
            return true;
        }

        var title = TitleBox.Text.Trim();
        var content = ContentBox.Text;
        var tags = TagsBox.Text.Trim();
        if (allowEmptyDraft && _editingId is null && title.Length == 0 && content.Trim().Length == 0 && tags.Length == 0)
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
            Interlocked.Increment(ref _selfWriteCount);
            try
            {
                if (_editingId is null)
                {
                    var note = _services.Data.AddNote(title, content, tags.Length == 0 ? null : tags);
                    _editingId = note.Id;
                    _lastLoadedUpdatedAt = note.UpdatedAt;
                }
                else
                {
                    var note = _services.Data.GetNote(_editingId);
                    if (note is null)
                    {
                        _dirty = false;
                        if (showFeedback)
                        {
                            BeginNew();
                            StatusBar.ShowMessage("这篇笔记已经不存在。", InfoBarSeverity.Warning);
                        }

                        return !showFeedback;
                    }

                    _services.Data.UpdateNote(note with { Title = title, ContentMd = content, Tags = tags.Length == 0 ? null : tags });
                    _lastLoadedUpdatedAt = _services.Data.GetNote(_editingId)?.UpdatedAt ?? _lastLoadedUpdatedAt;
                }
            }
            finally
            {
                Interlocked.Decrement(ref _selfWriteCount);
            }

            _dirty = false;
            UpdateDirtyHint();
            if (showFeedback)
            {
                StatusBar.ShowMessage("已保存。", InfoBarSeverity.Success);
            }

            return true;
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
            return false;
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingId is null)
        {
            var hasDraft = !string.IsNullOrWhiteSpace(TitleBox.Text) || !string.IsNullOrWhiteSpace(TagsBox.Text) || !string.IsNullOrWhiteSpace(ContentBox.Text);
            if (!hasDraft)
            {
                StatusBar.ShowMessage("先选择一篇已保存的笔记。", InfoBarSeverity.Warning);
                return;
            }

            if (!await AppHelpers.ConfirmAsync(XamlRoot, "舍弃草稿", "当前未保存的草稿将被清空。", "舍弃"))
            {
                return;
            }

            BeginNew();
            StatusBar.ShowMessage("已舍弃草稿。", InfoBarSeverity.Success);
            return;
        }

        var saved = _services.Data.GetNote(_editingId);
        var displayTitle = string.IsNullOrWhiteSpace(saved?.Title) ? "未命名笔记" : saved.Title;
        if (!await AppHelpers.ConfirmAsync(XamlRoot, "删除笔记", $"确定删除「{displayTitle}」吗？", "删除"))
        {
            return;
        }

        try
        {
            Interlocked.Increment(ref _selfWriteCount);
            bool deleted;
            try
            {
                deleted = _services.Data.DeleteNote(_editingId);
            }
            finally
            {
                Interlocked.Decrement(ref _selfWriteCount);
            }

            _editingId = null;
            _dirty = false;
            Reload(null, saveDraft: false);
            StatusBar.ShowMessage(deleted ? "已删除。" : "这篇笔记已经不存在。", deleted ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var rawName = string.IsNullOrWhiteSpace(TitleBox.Text) ? "笔记" : TitleBox.Text.Trim();
            var picker = new FileSavePicker
            {
                SuggestedFileName = ChatHelpers.SanitizeFileName(rawName),
            };
            picker.FileTypeChoices.Add("Markdown 文档", new List<string> { ".md" });
            if (!AppHelpers.InitPicker(picker))
            {
                return;
            }

            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            var body = ContentBox.Text;
            await FileIO.WriteTextAsync(file, body, UnicodeEncoding.Utf8);
            StatusBar.ShowMessage("已导出到 " + file.Path, InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_skipNextSearchReload)
        {
            _skipNextSearchReload = false;
            return;
        }

        if (_searchTimer is null)
        {
            Reload(_editingId, saveDraft: false);
        }
        else
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }
    }
}
