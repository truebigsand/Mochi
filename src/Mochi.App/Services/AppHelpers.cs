using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Theme;
using WinRT.Interop;

namespace Mochi.App.Services;

internal static class AppHelpers
{
    private static bool _dialogOpen;

    public static void ShowMessage(this InfoBar bar, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        bar.Severity = severity;
        bar.Title = "";
        bar.Message = message;
        bar.IsOpen = true;
    }

    public static bool InitPicker(object picker)
    {
        if (App.MainWindow is null)
        {
            return false;
        }

        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
        return true;
    }

    public static void OpenFolderInExplorer(string path, InfoBar? statusBar = null)
    {
        try
        {
            Directory.CreateDirectory(path);
            var trimmed = path.TrimEnd();
            if (trimmed.Length > 3 && trimmed.EndsWith('\\'))
            {
                trimmed = trimmed.TrimEnd('\\');
            }

            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            start.ArgumentList.Add(trimmed);
            Process.Start(start);
        }
        catch (Exception exception)
        {
            statusBar?.ShowMessage("无法打开目录：" + exception.Message, InfoBarSeverity.Error);
        }
    }

    public static async Task<ContentDialogResult> SafeShowDialogAsync(ContentDialog dialog, XamlRoot? xamlRoot)
    {
        if (xamlRoot is null || _dialogOpen)
        {
            return ContentDialogResult.None;
        }

        dialog.XamlRoot = xamlRoot;
        DialogTheme.Apply(dialog);
        _dialogOpen = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    public static async Task<bool> ConfirmAsync(
        XamlRoot? xamlRoot,
        string title,
        string content,
        string primaryText,
        string closeText = "取消",
        ContentDialogButton defaultButton = ContentDialogButton.Close)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = content,
            PrimaryButtonText = primaryText,
            CloseButtonText = closeText,
            DefaultButton = defaultButton,
        };
        return await SafeShowDialogAsync(dialog, xamlRoot) == ContentDialogResult.Primary;
    }

    public static async Task<string?> ShowRenameDialogAsync(
        XamlRoot? xamlRoot,
        string title,
        string placeholder,
        string automationName,
        string currentName)
    {
        var box = new TextBox
        {
            Text = currentName,
            PlaceholderText = placeholder,
            Width = 340,
        };
        AutomationProperties.SetName(box, automationName);
        var dialog = new ContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(currentName),
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(box.Text);
        dialog.Opened += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        return await SafeShowDialogAsync(dialog, xamlRoot) == ContentDialogResult.Primary
            ? box.Text.Trim()
            : null;
    }

    public static string FormatShortTime(long unixMs)
        => DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("MM-dd HH:mm");

    public static string TruncateSnippet(string text, int maxLength)
    {
        var single = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return single.Length <= maxLength ? single : single[..maxLength] + "…";
    }

    public static ListViewItem BuildSettingsListItem(string text, string? automationName = null)
    {
        var label = new TextBlock
        {
            Text = text,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var item = new ListViewItem { Content = label };
        ToolTipService.SetToolTip(item, text);
        AutomationProperties.SetName(item, automationName ?? text);
        return item;
    }

    public static Border BuildBadge(string text, bool dark, BadgeTone tone = BadgeTone.Neutral)
    {
        var (background, foreground) = tone switch
        {
            BadgeTone.Brand => (MochiPalette.AccentSoft(dark), MochiPalette.Accent(dark)),
            BadgeTone.Success => (MochiPalette.SuccessSoft(dark), MochiPalette.Success(dark)),
            BadgeTone.Warning => (MochiPalette.WarningSoft(dark), MochiPalette.Warning(dark)),
            BadgeTone.Danger => (MochiPalette.ErrorSoft(dark), MochiPalette.Error(dark)),
            _ => (MochiPalette.SubtleCard(dark), MochiPalette.SecondaryText(dark)),
        };

        return new Border
        {
            Background = background,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.Medium,
                Foreground = foreground,
            },
        };
    }

    public static Button BuildCompactIconButton(string glyph, string automationName, string? tooltip = null)
    {
        var style = Application.Current.Resources.TryGetValue("CompactIconButtonStyle", out var res) && res is Style s ? s : null;
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 13 },
            Style = style,
        };
        AutomationProperties.SetName(button, automationName);
        ToolTipService.SetToolTip(button, tooltip ?? automationName);
        return button;
    }
}
