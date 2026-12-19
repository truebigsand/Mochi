using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Mochi.App.Controls;

internal static class MochiPalette
{
    private static readonly Dictionary<string, SolidColorBrush> Cache = new();

    public static SolidColorBrush UserBubble(bool dark) => Brush(dark ? "#3E2C33" : "#F7DCE4");
    public static SolidColorBrush UserText(bool dark) => Brush(dark ? "#F7E9EC" : "#2E2326");
    public static SolidColorBrush Card(bool dark) => Brush(dark ? "#332A2E" : "#FFF8F4");
    public static SolidColorBrush CardStroke(bool dark) => Brush(dark ? "#514348" : "#EADDD2");
    public static SolidColorBrush CodeBackground(bool dark) => Brush(dark ? "#261F24" : "#F5EFE8");
    public static SolidColorBrush CodeStroke(bool dark) => Brush(dark ? "#453A40" : "#E7DBD1");
    public static SolidColorBrush CodeText(bool dark) => Brush(dark ? "#EDE6E8" : "#2B2B2B");
    public static SolidColorBrush Keyword(bool dark) => Brush(dark ? "#D69BD6" : "#A43A82");
    public static SolidColorBrush String(bool dark) => Brush(dark ? "#E0A184" : "#A31515");
    public static SolidColorBrush Comment(bool dark) => Brush(dark ? "#8FBF8A" : "#5E7B5A");
    public static SolidColorBrush Number(bool dark) => Brush(dark ? "#B7D5A8" : "#0A6E56");
    public static SolidColorBrush Accent(bool dark) => Brush(dark ? "#F2A9BB" : "#C25D7B");
    public static SolidColorBrush SecondaryText(bool dark) => Brush(dark ? "#B9AFB2" : "#6E625C");
    public static SolidColorBrush Error(bool dark) => Brush(dark ? "#F2B8B5" : "#B3261E");

    private static SolidColorBrush Brush(string hex)
    {
        if (Cache.TryGetValue(hex, out var cached))
        {
            return cached;
        }

        var value = hex.TrimStart('#');
        var color = Color.FromArgb(255, Convert.ToByte(value[..2], 16), Convert.ToByte(value[2..4], 16), Convert.ToByte(value[4..6], 16));
        var brush = new SolidColorBrush(color);
        Cache[hex] = brush;
        return brush;
    }
}
