using System.Diagnostics;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Theme;

namespace Mochi.App.Features.Settings;

internal static class SettingsUi
{
    public static ScrollViewer BuildPage(string title, string subtitle, ThemeService theme, params UIElement[] children)
    {
        var stack = new StackPanel
        {
            Spacing = 14,
            MaxWidth = 820,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        stack.Children.Add(new StackPanel
        {
            Spacing = 3,
            Margin = new Thickness(0, 0, 0, 4),
            Children =
            {
                new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                new TextBlock { Text = subtitle, FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap },
            },
        });

        foreach (var child in children)
        {
            stack.Children.Add(child);
        }

        var wrapper = new Grid
        {
            Padding = new Thickness(28, 24, 28, 24),
            Children = { stack },
        };

        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = wrapper,
        };
    }

    public static Border Card(ThemeService theme, UIElement content, double padding = 18) => new()
    {
        Background = theme.Brush("MochiSurfaceBrush"),
        BorderBrush = theme.Brush("MochiBorderBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(padding),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Child = content,
    };

    public static StackPanel Field(string label, UIElement control, ThemeService theme, string? hint = null)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = theme.Brush("MochiTextSecondaryBrush"),
        });
        panel.Children.Add(control);
        if (!string.IsNullOrWhiteSpace(hint))
        {
            panel.Children.Add(new TextBlock
            {
                Text = hint,
                FontSize = 12,
                Foreground = theme.Brush("MochiTextMutedBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        return panel;
    }

    public static Button MakeButton(string label, string styleKey, Action onClick)
    {
        var btn = new Button
        {
            Content = label,
            Style = Application.Current.Resources[styleKey] as Style,
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Button MakeButton(string label, string styleKey, Func<Task> onClick, TextBlock? statusTarget = null, ThemeService? theme = null)
    {
        var btn = new Button
        {
            Content = label,
            Style = Application.Current.Resources[styleKey] as Style,
        };
        btn.Click += async (_, _) =>
        {
            try
            {
                await onClick();
            }
            catch (Exception ex)
            {
                if (statusTarget is not null && theme is not null)
                {
                    ShowStatus(statusTarget, theme, ex.Message, isError: true);
                }
                else
                {
                    Debug.WriteLine($"Settings button action failed: {ex}");
                }
            }
        };
        return btn;
    }

    public static StackPanel ActionBarWithStatus(TextBlock statusText, params UIElement[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var button in buttons)
        {
            row.Children.Add(button);
        }

        return new StackPanel
        {
            Spacing = 6,
            Children = { row, statusText },
        };
    }

    public static TextBlock MakeStatus(ThemeService theme, string text = "", bool isError = false) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = theme.Brush(isError ? "MochiDangerBrush" : "MochiSuccessBrush"),
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static void ShowStatus(TextBlock target, ThemeService theme, string text, bool isError = false)
    {
        target.Text = text;
        target.Foreground = theme.Brush(isError ? "MochiDangerBrush" : "MochiSuccessBrush");
    }

    public static TextBlock SectionTitle(ThemeService theme, string text) => new()
    {
        Text = text,
        FontSize = 14,
        FontWeight = FontWeights.SemiBold,
        Foreground = theme.Brush("MochiTextBrush"),
    };

    public static Border ListItemCard(ThemeService theme, UIElement content, double horizontalPadding = 12, double verticalPadding = 10) => new()
    {
        Background = theme.Brush("MochiSurfaceAltBrush"),
        BorderBrush = theme.Brush("MochiBorderBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(horizontalPadding, verticalPadding, horizontalPadding, verticalPadding),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Child = content,
    };
}
