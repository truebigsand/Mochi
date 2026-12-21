using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Common;
using Mochi.App.Features.Chat;
using Mochi.Core.Domain;
using Windows.System;

namespace Mochi.App.Features.Daily;

public sealed partial class NotesView : UserControl
{
    private readonly AppHost _host;
    private readonly Debouncer _searchDebouncer;
    private readonly Debouncer _autoSaveDebouncer;
    private readonly Debouncer _previewDebouncer;
    private bool _suppressChange;
    private bool _suppressSelection;
    private bool _suppressTagFilter;
    private bool _ready;

    public NotesView(AppHost host, Window _)
    {
        _host = host;
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        _autoSaveDebouncer = new Debouncer(1200, host.Dispatcher);
        _previewDebouncer = new Debouncer(180, host.Dispatcher);
        ViewModel = new NotesViewModel(
            host.Notes,
            host.Todos,
            host.Events,
            host.Clipboard,
            host.Dialogs,
            host.Navigation,
            host.Dispatcher,
            host.Services.GetService<ILogger<NotesViewModel>>());
        InitializeComponent();
        ViewModel.TagsRefreshed += SyncTagCombo;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        _host.Theme.ThemeChanged += OnThemeChanged;
        _ready = true;
        ApplyModeLayout();
        Refresh();
    }

    public NotesViewModel ViewModel { get; }

    public Visibility InvertBool(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public void Refresh()
    {
        if (!_ready) return;
        _suppressTagFilter = true;
        try
        {
            var previousId = ViewModel.Current?.Id;
            ViewModel.Refresh();
            SyncTagCombo();
            if (ViewModel.Current?.Id != previousId)
            {
                LoadIntoEditor(ViewModel.Current);
            }

            SyncSelectedListItem();
            ApplyStatusTone();
        }
        finally
        {
            _suppressTagFilter = false;
        }
    }

    public void DisposeSubscriptions()
    {
        FlushPendingSave();
        ViewModel.TagsRefreshed -= SyncTagCombo;
        _searchDebouncer.Dispose();
        _autoSaveDebouncer.Dispose();
        _previewDebouncer.Dispose();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _host.Theme.ThemeChanged -= OnThemeChanged;
        ViewModel.Dispose();
    }

    public void SelectItem(string noteId)
    {
        FlushPendingSave();
        var note = ViewModel.Notes.FirstOrDefault(n => n.Id == noteId)?.Note ?? _host.Notes.Get(noteId);
        if (note is null) return;
        LoadIntoEditor(note);
        SyncSelectedListItem();
    }

    private void FlushPendingSave()
    {
        _autoSaveDebouncer.Cancel();
        if (ViewModel.IsDirty && ViewModel.Current is not null)
        {
            ViewModel.SaveCurrent(TitleBox.Text, TagsBox.Text, BodyBox.Text, isAutoSave: true);
        }
    }

    private void LoadIntoEditor(NoteItem? note)
    {
        _autoSaveDebouncer.Cancel();
        _previewDebouncer.Cancel();
        ViewModel.SelectNote(note);
        _suppressChange = true;
        try
        {
            TitleBox.Text = note?.Title ?? "";
            TagsBox.Text = note?.Tags ?? "";
            BodyBox.Text = note?.BodyMd ?? "";
        }
        finally
        {
            _suppressChange = false;
        }

        RenderPreview();
        ApplyStatusTone();
    }

    private void SyncSelectedListItem()
    {
        var target = ViewModel.Current is { } current
            ? ViewModel.Notes.FirstOrDefault(n => n.Id == current.Id)
            : null;
        if (!ReferenceEquals(NotesListView.SelectedItem, target))
        {
            _suppressSelection = true;
            try
            {
                NotesListView.SelectedItem = target;
            }
            finally
            {
                _suppressSelection = false;
            }
        }
    }

    private void SyncTagCombo()
    {
        var previous = _suppressTagFilter;
        _suppressTagFilter = true;
        try
        {
            var target = ViewModel.SelectedTag;
            var resolved = ViewModel.AvailableTags.Contains(target)
                ? target
                : NotesViewModel.AllTagsOption;
            if (TagFilterCombo.SelectedItem as string != resolved)
            {
                TagFilterCombo.SelectedItem = resolved;
            }
        }
        finally
        {
            _suppressTagFilter = previous;
        }
    }

    private void ApplyModeLayout()
    {
        if (!_ready) return;
        var mode = ViewModel.ViewMode;
        if (mode == "edit")
        {
            EditorCol.Width = new GridLength(1, GridUnitType.Star);
            PreviewCol.Width = new GridLength(0);
            EditorBorder.Visibility = Visibility.Visible;
            PreviewBorder.Visibility = Visibility.Collapsed;
            TitleCardBorder.Visibility = ViewModel.HasNote ? Visibility.Visible : Visibility.Collapsed;
            FormatToolbar.Visibility = ViewModel.HasNote ? Visibility.Visible : Visibility.Collapsed;
        }
        else if (mode == "preview")
        {
            EditorCol.Width = new GridLength(0);
            PreviewCol.Width = new GridLength(1, GridUnitType.Star);
            EditorBorder.Visibility = Visibility.Collapsed;
            PreviewBorder.Visibility = Visibility.Visible;
            TitleCardBorder.Visibility = Visibility.Collapsed;
            FormatToolbar.Visibility = Visibility.Collapsed;
            RenderPreview();
        }
        else
        {
            EditorCol.Width = new GridLength(1, GridUnitType.Star);
            PreviewCol.Width = new GridLength(1, GridUnitType.Star);
            EditorBorder.Visibility = Visibility.Visible;
            PreviewBorder.Visibility = Visibility.Visible;
            TitleCardBorder.Visibility = ViewModel.HasNote ? Visibility.Visible : Visibility.Collapsed;
            FormatToolbar.Visibility = ViewModel.HasNote ? Visibility.Visible : Visibility.Collapsed;
            RenderPreview();
        }
    }

    private void RenderPreview()
    {
        if (!_ready || ViewModel.ViewMode == "edit") return;
        if (ViewModel.Current is null)
        {
            PreviewTitleText.Text = "";
            PreviewTagsText.Text = "";
            PreviewTagsText.Visibility = Visibility.Collapsed;
            PreviewHost.Content = null;
            return;
        }

        PreviewTitleText.Text = string.IsNullOrWhiteSpace(TitleBox.Text) ? "无标题笔记" : TitleBox.Text.Trim();
        var tags = AppUtilities.SplitTags(TagsBox.Text);
        if (tags.Count > 0)
        {
            PreviewTagsText.Text = string.Join(" · ", tags.Select(t => $"#{t}"));
            PreviewTagsText.Visibility = Visibility.Visible;
        }
        else
        {
            PreviewTagsText.Text = "";
            PreviewTagsText.Visibility = Visibility.Collapsed;
        }

        PreviewHost.Content = string.IsNullOrWhiteSpace(BodyBox.Text)
            ? new TextBlock
            {
                Text = "暂无正文内容。",
                FontSize = 13,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
            }
            : MarkdownRenderer.Render(BodyBox.Text, _host.Theme, 14);
    }

    private void ApplyStatusTone()
    {
        var key = ViewModel.IsError
            ? "MochiDangerBrush"
            : ViewModel.IsDirty
                ? "MochiWarningBrush"
                : "MochiTextMutedBrush";
        StatusMetaText.Foreground = _host.Theme.Brush(key);
    }

    private void SaveNow(bool isAutoSave = false)
    {
        _autoSaveDebouncer.Cancel();
        ViewModel.SaveCurrent(TitleBox.Text, TagsBox.Text, BodyBox.Text, isAutoSave);
        SyncTagCombo();
        SyncSelectedListItem();
        ApplyStatusTone();
    }

    private void SwitchToNote(NoteItem target)
    {
        FlushPendingSave();
        LoadIntoEditor(target);
        SyncSelectedListItem();
    }

    private void CreateAndFocusNote()
    {
        FlushPendingSave();
        var created = ViewModel.CreateNote();
        LoadIntoEditor(created);
        SyncSelectedListItem();
        ApplyModeLayout();
        if (ViewModel.ViewMode != "preview")
        {
            TitleBox.SelectAll();
            TitleBox.Focus(FocusState.Programmatic);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NotesViewModel.HasNote))
        {
            ApplyModeLayout();
        }
        else if (e.PropertyName is nameof(NotesViewModel.IsError) or nameof(NotesViewModel.IsDirty))
        {
            ApplyStatusTone();
        }
    }

    private void OnThemeChanged()
    {
        ApplyStatusTone();
        RenderPreview();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => FlushPendingSave();

    private void OnModeSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_ready) return;
        ViewModel.ViewMode = (sender.SelectedItem as SelectorBarItem)?.Tag as string ?? "split";
        ApplyModeLayout();
    }

    private void OnNoteItemClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not NoteRowViewModel row || row.Id == ViewModel.Current?.Id) return;
        SwitchToNote(row.Note);
    }

    private void OnNoteSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || NotesListView.SelectedItem is not NoteRowViewModel row || row.Id == ViewModel.Current?.Id) return;
        SwitchToNote(row.Note);
    }

    private void OnNewNoteClicked(object sender, RoutedEventArgs e) => CreateAndFocusNote();
    private void OnSaveClicked(object sender, RoutedEventArgs e) => SaveNow(isAutoSave: false);

    private void OnAiActionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string action }) return;
        FlushPendingSave();
        ViewModel.AskAssistant(action);
    }

    private async void OnPreviewAttachmentClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null || ViewModel.Current is not { } current) return;
        await AttachmentUiHelper.ShowPreviewDialogAsync(
            _host,
            XamlRoot,
            current.AttachmentPath,
            ViewModel.AttachmentName,
            current.MediaType,
            () =>
            {
                FlushPendingSave();
                ViewModel.AskAssistant("chat", current);
            });
    }

    private void OnOpenAttachmentFolderClicked(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Current?.AttachmentPath is { } path && !AttachmentUiHelper.TryOpen(path, revealFolder: true, out var error) && error is not null)
        {
            ViewModel.ReportError(error);
            ApplyStatusTone();
        }
    }

    private async void OnClearAttachmentClicked(object sender, RoutedEventArgs e)
    {
        await ViewModel.ClearAttachmentAsync();
        ApplyStatusTone();
    }

    private void OnSaveAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SaveNow(isAutoSave: false);
    }

    private void OnNewNoteAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        CreateAndFocusNote();
    }

    private void OnFocusSearchAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Programmatic);
        SearchBox.SelectAll();
    }

    private async void OnExportClicked(object sender, RoutedEventArgs e)
    {
        FlushPendingSave();
        await ViewModel.ExportAsync(TitleBox.Text, BodyBox.Text);
        ApplyStatusTone();
    }

    private async void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (await ViewModel.DeleteCurrentAsync())
        {
            LoadIntoEditor(ViewModel.Current);
            SyncSelectedListItem();
            SyncTagCombo();
        }
    }

    private void OnMoreClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || ViewModel.Current is not { } current) return;
        BuildNoteMenu(current, useEditorText: true).ShowAt(fe);
    }

    private void OnListRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: NoteRowViewModel row } fe) return;
        e.Handled = true;
        var isCurrent = ViewModel.Current?.Id == row.Id;
        BuildNoteMenu(row.Note, useEditorText: isCurrent).ShowAt(fe, e.GetPosition(fe));
    }

    private MenuFlyout BuildNoteMenu(NoteItem note, bool useEditorText)
    {
        var title = useEditorText ? TitleBox.Text : note.Title;
        var body = useEditorText ? BodyBox.Text : note.BodyMd;
        var menu = new MenuFlyout();
        menu.Items.Add(MakeItem("复制 Markdown", "\uE8C8", () => ViewModel.CopyMarkdown(title, body)));
        menu.Items.Add(MakeItem("创建副本", "\uE8C8", () =>
        {
            if (useEditorText && ViewModel.IsDirty) SaveNow(isAutoSave: true);
            var latest = _host.Notes.Get(note.Id) ?? note;
            if (ViewModel.DuplicateNote(latest) is { } copy)
            {
                LoadIntoEditor(copy);
                SyncSelectedListItem();
            }
        }));
        menu.Items.Add(MakeItem("导出 .md", "\uEDE1", async () =>
        {
            if (useEditorText) FlushPendingSave();
            await ViewModel.ExportAsync(title, body);
        }));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("转为待办", "\uE73E", () =>
        {
            if (useEditorText && ViewModel.IsDirty) SaveNow(isAutoSave: true);
            ViewModel.ConvertToTodo(_host.Notes.Get(note.Id) ?? note);
        }));
        menu.Items.Add(MakeItem("交给助手总结", "\uE8BD", () =>
        {
            if (useEditorText) FlushPendingSave();
            ViewModel.AskAssistant("summarize", _host.Notes.Get(note.Id) ?? note);
        }));
        menu.Items.Add(MakeItem("交给助手讨论", "\uE8BD", () =>
        {
            if (useEditorText) FlushPendingSave();
            ViewModel.SendToChat(_host.Notes.Get(note.Id) ?? note);
        }));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("删除", "\uE74D", async () =>
        {
            var wasCurrent = ViewModel.Current?.Id == note.Id;
            if (await ViewModel.DeleteNoteAsync(note) && wasCurrent)
            {
                LoadIntoEditor(ViewModel.Current);
                SyncSelectedListItem();
                SyncTagCombo();
            }
        }));
        return menu;
    }

    private static MenuFlyoutItem MakeItem(string text, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => action();
        return item;
    }

    private void OnEditorChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressChange || ViewModel.Current is null) return;
        ViewModel.MarkDirty(BodyBox.Text);
        _autoSaveDebouncer.Schedule(() =>
        {
            if (ViewModel.IsDirty && ViewModel.Current is not null)
            {
                SaveNow(isAutoSave: true);
            }
        });
        if (ViewModel.ViewMode != "edit")
        {
            _previewDebouncer.Schedule(RenderPreview);
        }
    }

    private void OnBodyKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Tab) return;
        e.Handled = true;
        InsertAtSelection("  ", 0);
    }

    private void OnFormatClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } || ViewModel.Current is null) return;
        var selected = BodyBox.SelectedText ?? "";
        switch (tag)
        {
            case "h2":
                PrefixLines("## ");
                break;
            case "bold":
                WrapSelection("**", "**", selected.Length > 0 ? selected : "粗体文本");
                break;
            case "italic":
                WrapSelection("*", "*", selected.Length > 0 ? selected : "斜体文本");
                break;
            case "code":
                WrapSelection("`", "`", selected.Length > 0 ? selected : "code");
                break;
            case "codeblock":
                WrapSelection("```\n", "\n```", selected.Length > 0 ? selected : "代码");
                break;
            case "list":
                PrefixLines("- ");
                break;
            case "task":
                PrefixLines("- [ ] ");
                break;
            case "quote":
                PrefixLines("> ");
                break;
            case "link":
                var label = selected.Length > 0 ? selected : "链接文本";
                WrapSelection("[", "](https://)", label);
                break;
        }
    }

    private void WrapSelection(string prefix, string suffix, string inner)
    {
        var start = BodyBox.SelectionStart;
        var len = BodyBox.SelectionLength;
        var text = BodyBox.Text;
        var replacement = prefix + inner + suffix;
        BodyBox.Text = text[..start] + replacement + text[(start + len)..];
        BodyBox.SelectionStart = start + prefix.Length;
        BodyBox.SelectionLength = inner.Length;
        BodyBox.Focus(FocusState.Programmatic);
    }

    private void PrefixLines(string prefix)
    {
        var start = BodyBox.SelectionStart;
        var len = BodyBox.SelectionLength;
        var text = BodyBox.Text;
        var lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        var blockEnd = len > 0 ? start + len : start;
        var segment = text[lineStart..blockEnd];
        var replaced = prefix + segment.Replace("\n", "\n" + prefix);
        BodyBox.Text = text[..lineStart] + replaced + text[blockEnd..];
        BodyBox.SelectionStart = lineStart + replaced.Length;
        BodyBox.SelectionLength = 0;
        BodyBox.Focus(FocusState.Programmatic);
    }

    private void InsertAtSelection(string snippet, int cursorBack)
    {
        var start = BodyBox.SelectionStart;
        var len = BodyBox.SelectionLength;
        var text = BodyBox.Text;
        BodyBox.Text = text[..start] + snippet + text[(start + len)..];
        BodyBox.SelectionStart = start + snippet.Length - cursorBack;
        BodyBox.SelectionLength = 0;
        BodyBox.Focus(FocusState.Programmatic);
    }

    private void OnTagFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _suppressTagFilter) return;
        ViewModel.SelectedTag = TagFilterCombo.SelectedItem as string ?? NotesViewModel.AllTagsOption;
        ViewModel.Refresh();
        SyncSelectedListItem();
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        ViewModel.SortMode = (SortCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "updated";
        ViewModel.Refresh();
        SyncSelectedListItem();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text;
        _searchDebouncer.Schedule(() =>
        {
            ViewModel.SearchQuery = query;
            Refresh();
        });
    }
}
