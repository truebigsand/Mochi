using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Mochi.App.Services;

public static class DialogTheme
{
    public static void Apply(ContentDialog dialog)
    {
        var appResources = Application.Current.Resources;
        foreach (var key in new[] { "TextControlBorderBrushFocused", "ComboBoxBackgroundBorderBrushFocused" })
        {
            if (appResources.TryGetValue(key, out var value))
            {
                dialog.Resources[key] = value;
            }
        }

        dialog.Opened += (_, _) =>
        {
            var queue = dialog.DispatcherQueue;
            queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => ApplyButtonStyles(dialog));
            var timer = queue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(32);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                ApplyButtonStyles(dialog);
            };
            timer.Start();
        };
    }

    private static void ApplyButtonStyles(ContentDialog dialog)
    {
        var resources = Application.Current.Resources;
        if (!resources.TryGetValue("BrandAccentButtonStyle", out var accentValue) || accentValue is not Style accent ||
            !resources.TryGetValue("MochiSecondaryButtonStyle", out var secondaryValue) || secondaryValue is not Style secondary)
        {
            return;
        }

        var buttons = new (string? Text, Button? Control)[]
        {
            (dialog.PrimaryButtonText, FindButton(dialog, dialog.PrimaryButtonText)),
            (dialog.SecondaryButtonText, FindButton(dialog, dialog.SecondaryButtonText)),
            (dialog.CloseButtonText, FindButton(dialog, dialog.CloseButtonText)),
        };

        var defaultText = dialog.DefaultButton switch
        {
            ContentDialogButton.Primary => dialog.PrimaryButtonText,
            ContentDialogButton.Secondary => dialog.SecondaryButtonText,
            ContentDialogButton.Close => dialog.CloseButtonText,
            _ => dialog.PrimaryButtonText,
        };

        foreach (var (_, button) in buttons)
        {
            if (button is not null)
            {
                button.Style = secondary;
            }
        }

        if (string.IsNullOrEmpty(defaultText))
        {
            return;
        }

        foreach (var (text, button) in buttons)
        {
            if (button is not null && text == defaultText)
            {
                button.Style = accent;
                break;
            }
        }
    }

    private static Button? FindButton(DependencyObject root, string? content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return null;
        }

        var pending = new Queue<DependencyObject>();
        pending.Enqueue(root);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (current is Button button && string.Equals(button.Content as string, content, StringComparison.Ordinal))
            {
                return button;
            }

            var count = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < count; i++)
            {
                pending.Enqueue(VisualTreeHelper.GetChild(current, i));
            }
        }

        return null;
    }
}