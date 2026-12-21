using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mochi.App.Common;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Daily;

internal static class AttachmentUiHelper
{
    public static string FormatFileMeta(string? path, string? displayName, string? mediaType)
    {
        var name = string.IsNullOrWhiteSpace(displayName)
            ? (string.IsNullOrWhiteSpace(path) ? "未命名附件" : Path.GetFileName(path))
            : displayName;
        var sizePart = "";
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                sizePart = $" · {AppUtilities.FormatBytes(new FileInfo(path).Length)}";
            }
            catch (IOException)
            {
            }
        }

        var kindPart = AttachmentStore.IsImageMedia(name, mediaType) ? "图片" : Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
        if (kindPart.Length == 0)
        {
            kindPart = "文件";
        }

        return $"{kindPart}{sizePart}";
    }

    public static string? BuildInlineSnippet(AttachmentStore store, string? path, string? name, string? mediaType, int maxLines = 3)
    {
        var preview = store.TryReadTextPreview(path, name, mediaType, maxBytes: 1024);
        if (string.IsNullOrWhiteSpace(preview))
        {
            return null;
        }

        var lines = preview
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Take(maxLines)
            .ToList();
        var joined = string.Join("\n", lines).TrimEnd();
        return joined.Length > 260 ? joined[..260] + "…" : joined;
    }

    public static ImageSource? TryLoadThumbnail(string? path, string? name, string? mediaType, int decodePixelWidth = 320)
    {
        if (string.IsNullOrWhiteSpace(path) || !AttachmentStore.IsImageMedia(name ?? path, mediaType) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var bmp = new BitmapImage
            {
                DecodePixelWidth = decodePixelWidth,
                UriSource = new Uri(path),
            };
            return bmp;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static bool TryOpen(string path, bool revealFolder, out string? error)
    {
        error = null;
        try
        {
            if (revealFolder)
            {
                if (File.Exists(path))
                {
                    Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{path}\"", UseShellExecute = true });
                    return true;
                }

                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
                    return true;
                }

                error = $"附件路径不存在：{path}";
                return false;
            }

            if (!File.Exists(path) && !Directory.Exists(path))
            {
                error = $"附件不存在：{path}";
                return false;
            }

            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            error = $"打开失败：{ex.Message}";
            return false;
        }
    }

    public static async Task ShowPreviewDialogAsync(
        AppHost host,
        XamlRoot xamlRoot,
        string? path,
        string? name,
        string? mediaType,
        Action? onAskAssistant = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var display = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(path) : name;
        var panel = new StackPanel { Spacing = 10, MinWidth = 460, MaxWidth = 680 };
        panel.Children.Add(new TextBlock
        {
            Text = FormatFileMeta(path, display, mediaType) + "\n" + path,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = host.Theme.Brush("MochiTextMutedBrush"),
        });

        if (TryLoadThumbnail(path, display, mediaType, decodePixelWidth: 960) is { } img)
        {
            panel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderBrush = host.Theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                Child = new Image { Source = img, MaxHeight = 360, Stretch = Stretch.Uniform },
            });
        }
        else if (host.Attachments.TryReadTextPreview(path, display, mediaType, maxBytes: 4096) is { } preview)
        {
            var box = new TextBox
            {
                Text = preview.Length == 0 ? "（空文件）" : preview,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
                FontSize = 12,
                MinHeight = 180,
                MaxHeight = 380,
            };
            ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
            panel.Children.Add(box);
        }
        else
        {
            panel.Children.Add(new TextBlock
            {
                Text = "该格式不做程序化解析，可打开本地文件查看，或交给助手在会话中决定如何分析。",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = host.Theme.Brush("MochiTextSecondaryBrush"),
            });
        }

        var dialog = new ContentDialog
        {
            Title = display,
            Content = panel,
            PrimaryButtonText = onAskAssistant is not null ? "交给助手分析" : "打开文件",
            SecondaryButtonText = onAskAssistant is not null ? "打开文件" : null,
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Primary,
        };
        var result = await host.Dialogs.ShowDialogAsync(xamlRoot, dialog);
        if (result == ContentDialogResult.Primary)
        {
            if (onAskAssistant is not null)
            {
                onAskAssistant();
            }
            else
            {
                TryOpen(path, revealFolder: false, out _);
            }
        }
        else if (result == ContentDialogResult.Secondary)
        {
            TryOpen(path, revealFolder: false, out _);
        }
    }
}
