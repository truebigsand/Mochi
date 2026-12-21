using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Common;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Core;

namespace Mochi.App.Features.Daily;

public sealed partial class CapturesView : UserControl
{
    private readonly AppHost _host;
    private readonly Debouncer _searchDebouncer;
    private readonly bool _ready;
    private bool _suppressTagFilter;

    public CapturesView(AppHost host)
    {
        _host = host;
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        ViewModel = new CapturesViewModel(
            host.Captures,
            host.Notes,
            host.Todos,
            host.Attachments,
            host.Events,
            host.Clipboard,
            host.Dialogs,
            host.Navigation,
            host.Dispatcher,
            host.Services.GetService<ILogger<CapturesViewModel>>());
        InitializeComponent();
        ViewModel.TagsRefreshed += SyncTagCombo;
        _ready = true;
        Refresh();
    }

    public CapturesViewModel ViewModel { get; }

    public void Refresh()
    {
        if (!_ready) return;
        _suppressTagFilter = true;
        try
        {
            ViewModel.Refresh();
            SyncTagCombo();
        }
        finally
        {
            _suppressTagFilter = false;
        }
    }

    public void DisposeSubscriptions()
    {
        ViewModel.TagsRefreshed -= SyncTagCombo;
        _searchDebouncer.Dispose();
        ViewModel.Dispose();
    }

    public void SelectItem(string captureId)
    {
        var item = ViewModel.Items.FirstOrDefault(r => r.Id == captureId);
        if (item is not null)
        {
            CaptureListView.ScrollIntoView(item);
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
                : CapturesViewModel.AllTagsOption;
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

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer.ContentTemplateRoot is not Border border || border.FindName("ThumbImage") is not Image thumb)
        {
            return;
        }

        if (args.InRecycleQueue || args.Item is not CaptureRowViewModel row || !row.IsImage)
        {
            thumb.Source = null;
            return;
        }

        thumb.Source = AttachmentUiHelper.TryLoadThumbnail(row.AttachmentPath, row.AttachmentName, row.MediaType, decodePixelWidth: 320);
    }

    private void AddCurrent()
    {
        if (ViewModel.AddCapture(NewCaptureBox.Text, TagsBox.Text))
        {
            NewCaptureBox.Text = "";
            TagsBox.Text = "";
            SyncTagCombo();
        }
    }

    private void OnAddCaptureClicked(object sender, RoutedEventArgs e) => AddCurrent();
    private void OnAiOrganizeClicked(object sender, RoutedEventArgs e) => ViewModel.AiOrganizeInbox();
    private void OnViewConvertedClicked(object sender, RoutedEventArgs e) => ViewModel.ViewLastConverted();
    private void OnUndoConvertClicked(object sender, RoutedEventArgs e) => ViewModel.UndoLastConvert();
    private void OnClearStatusClicked(object sender, RoutedEventArgs e) => ViewModel.ClearStatus();

    private void OnNewCaptureKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        if ((ctrl & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down || ReferenceEquals(sender, TagsBox))
        {
            e.Handled = true;
            AddCurrent();
        }
    }

    private async void OnNewCapturePaste(object sender, TextControlPasteEventArgs e)
    {
        try
        {
            var data = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Bitmap))
            {
                return;
            }

            e.Handled = true;
            var reference = await data.GetBitmapAsync();
            using var stream = await reference.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using var pngStream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, pngStream);
            var pixels = await decoder.GetPixelDataAsync();
            encoder.SetPixelData(
                decoder.BitmapPixelFormat,
                decoder.BitmapAlphaMode,
                decoder.PixelWidth,
                decoder.PixelHeight,
                decoder.DpiX,
                decoder.DpiY,
                pixels.DetachPixelData());
            await encoder.FlushAsync();

            var bytes = new byte[pngStream.Size];
            using var reader = new DataReader(pngStream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)pngStream.Size);
            reader.ReadBytes(bytes);

            var caption = NewCaptureBox.Text;
            var tags = TagsBox.Text;
            if (await ViewModel.SavePastedImageAsync($"paste-{DateTime.Now:yyyyMMdd-HHmmss}.png", bytes, "image/png", caption, tags))
            {
                NewCaptureBox.Text = "";
                TagsBox.Text = "";
                SyncTagCombo();
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportError($"粘贴图片失败：{ex.Message}");
        }
    }

    private void OnImportClipboardClicked(object sender, RoutedEventArgs e)
    {
        ViewModel.ImportClipboard();
        SyncTagCombo();
    }

    private void OnDeliverSelectedClicked(object sender, RoutedEventArgs e) => ViewModel.DeliverSelected();
    private void OnBatchToNoteClicked(object sender, RoutedEventArgs e) => ViewModel.ConvertSelectedToNote();
    private void OnBatchToTodoClicked(object sender, RoutedEventArgs e) => ViewModel.ConvertSelectedToTodos();
    private async void OnBatchDeleteClicked(object sender, RoutedEventArgs e) => await ViewModel.DeleteSelectedAsync();
    private void OnClearSelectionClicked(object sender, RoutedEventArgs e) => ViewModel.SetAllSelected(false);

    private void OnSelectAllClicked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox cb)
        {
            ViewModel.SetAllSelected(cb.IsChecked == true);
        }
    }

    private void OnItemCheckClicked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: CaptureRowViewModel row } cb)
        {
            ViewModel.ToggleSelection(row, cb.IsChecked == true);
        }
    }

    private async void OnEditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            await ShowEditDialogAsync(row);
        }
    }

    private async void OnRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            await ShowEditDialogAsync(row);
        }
    }

    private async Task ShowEditDialogAsync(CaptureRowViewModel row)
    {
        if (XamlRoot is null) return;
        var textBox = new TextBox
        {
            Text = row.Text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinWidth = 420,
            MinHeight = 120,
            MaxHeight = 280,
            PlaceholderText = row.HasAttachment ? "附言（可选）" : "速记内容",
        };
        ScrollViewer.SetVerticalScrollBarVisibility(textBox, ScrollBarVisibility.Auto);
        var tagsBox = new TextBox
        {
            Text = row.Item.Tags ?? "",
            PlaceholderText = "标签（逗号分隔，可选）",
        };
        var errorText = new TextBlock
        {
            FontSize = 12,
            Foreground = _host.Theme.Brush("MochiDangerBrush"),
            Visibility = Visibility.Collapsed,
        };
        var panel = new StackPanel { Spacing = 10 };
        if (row.HasAttachment)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"关联附件：{row.AttachmentName}（{row.AttachmentMeta}）",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
            });
        }

        panel.Children.Add(textBox);
        panel.Children.Add(tagsBox);
        panel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = "编辑速记",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(textBox.Text) && !row.HasAttachment)
            {
                args.Cancel = true;
                errorText.Text = "速记内容不能为空。";
                errorText.Visibility = Visibility.Visible;
            }
        };

        if (await _host.Dialogs.ShowDialogAsync(XamlRoot, dialog) == ContentDialogResult.Primary)
        {
            ViewModel.UpdateCapture(row, textBox.Text, tagsBox.Text);
            SyncTagCombo();
        }
    }

    private void OnCopyClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            ViewModel.CopyItem(row);
        }
    }

    private void OnToTodoClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            ViewModel.ConvertToTodo(row);
        }
    }

    private void OnToNoteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            ViewModel.ConvertToNote(row);
        }
    }

    private void OnAskAnalyzeClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            ViewModel.AskAssistantAnalyze(row);
        }
    }

    private async void OnPreviewAttachmentClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is not null && sender is FrameworkElement { DataContext: CaptureRowViewModel row })
        {
            await AttachmentUiHelper.ShowPreviewDialogAsync(
                _host,
                XamlRoot,
                row.AttachmentPath,
                row.AttachmentName,
                row.MediaType,
                () => ViewModel.AskAssistantAnalyze(row));
        }
    }

    private void OnMoreClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row } fe)
        {
            BuildRowMenu(row).ShowAt(fe);
        }
    }

    private void OnRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel row } fe)
        {
            e.Handled = true;
            BuildRowMenu(row).ShowAt(fe, e.GetPosition(fe));
        }
    }

    private MenuFlyout BuildRowMenu(CaptureRowViewModel row)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(MakeItem("编辑", "\uE70F", async () => await ShowEditDialogAsync(row)));
        menu.Items.Add(MakeItem("复制", "\uE8C8", () => ViewModel.CopyItem(row)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("交给助手分析", "\uE8BD", () => ViewModel.AskAssistantAnalyze(row)));
        menu.Items.Add(MakeItem("交给助手拆解", "\uE8BD", () => ViewModel.AskAssistantBreakdown(row)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("转为待办", "\uE73E", () => ViewModel.ConvertToTodo(row)));
        menu.Items.Add(MakeItem("转为笔记", "\uE70B", () => ViewModel.ConvertToNote(row)));
        if (row.HasAttachment && row.AttachmentPath is { } attach)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MakeItem("预览附件", "\uE723", async () =>
            {
                if (XamlRoot is not null)
                {
                    await AttachmentUiHelper.ShowPreviewDialogAsync(
                        _host,
                        XamlRoot,
                        attach,
                        row.AttachmentName,
                        row.MediaType,
                        () => ViewModel.AskAssistantAnalyze(row));
                }
            }));
            menu.Items.Add(MakeItem("打开附件", "\uE8E5", () => OpenAttachment(attach, revealFolder: false)));
            menu.Items.Add(MakeItem("打开所在文件夹", "\uE838", () => OpenAttachment(attach, revealFolder: true)));
            menu.Items.Add(MakeItem("复制附件路径", "\uE8C8", () => ViewModel.CopyText(attach, "已复制附件路径")));
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("删除", "\uE74D", async () => await ViewModel.DeleteAsync(row)));
        return menu;
    }

    private static MenuFlyoutItem MakeItem(string text, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => action();
        return item;
    }

    private void OnTagChipClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: string tag })
        {
            ViewModel.SelectedTag = tag;
            Refresh();
        }
    }

    private void OnOpenAttachmentClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel { AttachmentPath: { } path } })
        {
            OpenAttachment(path, revealFolder: false);
        }
    }

    private void OnOpenAttachmentFolderClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CaptureRowViewModel { AttachmentPath: { } path } })
        {
            OpenAttachment(path, revealFolder: true);
        }
    }

    private void OpenAttachment(string path, bool revealFolder)
    {
        if (!AttachmentUiHelper.TryOpen(path, revealFolder, out var error) && error is not null)
        {
            ViewModel.ReportError(error);
        }
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        ViewModel.RangeTag = (RangeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
        ViewModel.SourceTag = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
        Refresh();
    }

    private void OnTagFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _suppressTagFilter) return;
        ViewModel.SelectedTag = TagFilterCombo.SelectedItem as string ?? CapturesViewModel.AllTagsOption;
        ViewModel.Refresh();
    }

    private void OnClearFiltersClicked(object sender, RoutedEventArgs e)
    {
        _suppressTagFilter = true;
        try
        {
            SearchBox.Text = "";
            RangeCombo.SelectedIndex = 0;
            SourceCombo.SelectedIndex = 0;
            ViewModel.ClearFilters();
            SyncTagCombo();
        }
        finally
        {
            _suppressTagFilter = false;
        }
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

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(StandardDataFormats.Text))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var files = items.OfType<IStorageItem>().Select(i => (i.Name, i.Path)).ToList();
                await ViewModel.SaveDroppedFilesAsync(files);
                return;
            }

            if (e.DataView.Contains(StandardDataFormats.Text))
            {
                var text = await e.DataView.GetTextAsync();
                ViewModel.SaveDroppedText(text);
            }
        }
        catch (Exception ex)
        {
            ViewModel.ReportError($"拖入失败：{ex.Message}");
        }
    }
}
