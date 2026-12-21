using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Theme;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Mochi.App.Platform;

public sealed class DialogService(ThemeService theme)
{
    private readonly SemaphoreSlim _dialogLock = new(1, 1);

    public async Task<ContentDialogResult> ShowDialogAsync(XamlRoot xamlRoot, ContentDialog dialog)
    {
        await _dialogLock.WaitAsync();
        try
        {
            dialog.XamlRoot = xamlRoot;
            dialog.RequestedTheme = theme.CurrentElementTheme;
            ApplyButtonStyles(dialog);
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogLock.Release();
        }
    }

    public async Task<bool> ConfirmAsync(
        XamlRoot xamlRoot,
        string title,
        string content,
        string primaryText = "确定",
        string closeText = "取消",
        bool danger = false)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = content, TextWrapping = TextWrapping.Wrap, Foreground = theme.Brush("MochiTextSecondaryBrush") },
            PrimaryButtonText = primaryText,
            CloseButtonText = closeText,
            DefaultButton = danger ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        if (danger)
        {
            dialog.PrimaryButtonStyle = Application.Current.Resources["DangerButtonStyle"] as Style;
        }

        return await ShowDialogAsync(xamlRoot, dialog) == ContentDialogResult.Primary;
    }

    public async Task AlertAsync(XamlRoot xamlRoot, string title, string content)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = content, TextWrapping = TextWrapping.Wrap, Foreground = theme.Brush("MochiTextSecondaryBrush") },
            CloseButtonText = "知道了",
        };
        await ShowDialogAsync(xamlRoot, dialog);
    }

    public async Task<string?> ShowRenameAsync(XamlRoot xamlRoot, string title, string currentValue, string placeholder = "请输入新名称")
    {
        var box = new TextBox
        {
            Text = currentValue,
            PlaceholderText = placeholder,
            MinWidth = 300,
        };
        box.SelectAll();

        var dialog = new ContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        var result = await ShowDialogAsync(xamlRoot, dialog);
        if (result != ContentDialogResult.Primary)
        {
            return null;
        }

        var trimmed = box.Text.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    public async Task<string?> PickFolderAsync(Window window)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(Window window, params string[] extensions)
    {
        var picker = new FileOpenPicker();
        if (extensions.Length == 0)
        {
            picker.FileTypeFilter.Add("*");
        }
        else
        {
            foreach (var ext in extensions)
            {
                picker.FileTypeFilter.Add(ext);
            }
        }

        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        var files = await picker.PickMultipleFilesAsync();
        return files.Select(f => f.Path).ToList();
    }

    public async Task<string?> PickSaveFileAsync(Window window, string suggestedName, string fileTypeLabel, string extension)
    {
        var picker = new FileSavePicker
        {
            SuggestedFileName = suggestedName,
        };
        picker.FileTypeChoices.Add(fileTypeLabel, [extension]);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    private static void ApplyButtonStyles(ContentDialog dialog)
    {
        if (dialog.PrimaryButtonStyle is null && Application.Current.Resources["PrimaryButtonStyle"] is Style primary)
        {
            dialog.PrimaryButtonStyle = primary;
        }

        if (dialog.CloseButtonStyle is null && Application.Current.Resources["OutlineButtonStyle"] is Style outline)
        {
            dialog.CloseButtonStyle = outline;
        }
    }
}
