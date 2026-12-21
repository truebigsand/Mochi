using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Common;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Daily;

public sealed partial class NotesView : UserControl
{
    private readonly Debouncer _searchDebouncer;
    private bool _suppressChange;
    private bool _suppressSelection;

    public NotesView(AppHost host, Window _)
    {
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        ViewModel = new NotesViewModel(host.Notes, host.Events, host.Dialogs, host.Dispatcher);
        InitializeComponent();
        Refresh();
    }

    public NotesViewModel ViewModel { get; }

    public void Refresh()
    {
        var previousId = ViewModel.Current?.Id;
        ViewModel.Refresh();
        if (ViewModel.Current?.Id != previousId)
        {
            LoadIntoEditor(ViewModel.Current);
        }

        SyncSelectedListItem();
    }

    public void DisposeSubscriptions()
    {
        _searchDebouncer.Dispose();
        ViewModel.Dispose();
    }

    private void LoadIntoEditor(NoteItem? note)
    {
        ViewModel.SelectNote(note);
        _suppressChange = true;
        TitleBox.Text = note?.Title ?? "";
        TagsBox.Text = note?.Tags ?? "";
        BodyBox.Text = note?.BodyMd ?? "";
        _suppressChange = false;
    }

    public void SelectItem(string noteId)
    {
        var note = ViewModel.Notes.FirstOrDefault(n => n.Id == noteId)?.Note;
        if (note is null)
        {
            return;
        }

        LoadIntoEditor(note);
        SyncSelectedListItem();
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

    private async void OnNoteItemClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not NoteRowViewModel row || row.Id == ViewModel.Current?.Id)
        {
            return;
        }

        await SwitchToNoteAsync(row.Note);
    }

    private async void OnNoteSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || NotesListView.SelectedItem is not NoteRowViewModel row || row.Id == ViewModel.Current?.Id)
        {
            return;
        }

        await SwitchToNoteAsync(row.Note);
    }

    private async Task SwitchToNoteAsync(NoteItem target)
    {
        if (!await ViewModel.ConfirmDiscardIfDirtyAsync())
        {
            SyncSelectedListItem();
            return;
        }

        LoadIntoEditor(target);
        SyncSelectedListItem();
    }

    private async void OnNewNoteClicked(object sender, RoutedEventArgs e)
    {
        if (!await ViewModel.ConfirmDiscardIfDirtyAsync()) return;
        var created = ViewModel.CreateNote();
        LoadIntoEditor(created);
        SyncSelectedListItem();
        TitleBox.SelectAll();
        TitleBox.Focus(FocusState.Programmatic);
    }

    private void OnSaveClicked(object sender, RoutedEventArgs e)
    {
        ViewModel.SaveCurrent(TitleBox.Text, TagsBox.Text, BodyBox.Text);
        SyncSelectedListItem();
    }

    private void OnSaveAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.SaveCurrent(TitleBox.Text, TagsBox.Text, BodyBox.Text);
        SyncSelectedListItem();
    }

    private async void OnExportClicked(object sender, RoutedEventArgs e)
        => await ViewModel.ExportAsync(TitleBox.Text, BodyBox.Text);

    private async void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (await ViewModel.DeleteCurrentAsync())
        {
            LoadIntoEditor(ViewModel.Current);
            SyncSelectedListItem();
        }
    }

    private void OnEditorChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressChange || ViewModel.Current is null) return;
        ViewModel.MarkDirty();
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
