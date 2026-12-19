using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Mochi.App.Controls;

internal static class MochiPalette
{
    private static readonly Dictionary<string, SolidColorBrush> Cache = new();

    public static SolidColorBrush UserBubble(bool dark) => Brush(dark ? "#3A242C" : "#F7DCE4");
    public static SolidColorBrush UserBubbleStroke(bool dark) => Brush(dark ? "#5C3A45" : "#EBC4D1");
    public static SolidColorBrush UserText(bool dark) => Brush(dark ? "#F7E9EC" : "#2E2326");
    public static SolidColorBrush Card(bool dark) => Brush(dark ? "#252933" : "#FFFFFF");
    public static SolidColorBrush CardStroke(bool dark) => Brush(dark ? "#3C414D" : "#E4DED9");
    public static SolidColorBrush CodeBackground(bool dark) => Brush(dark ? "#1D2129" : "#F5F1ED");
    public static SolidColorBrush CodeStroke(bool dark) => Brush(dark ? "#343A47" : "#E7DBD1");
    public static SolidColorBrush CodeText(bool dark) => Brush(dark ? "#ECEFF4" : "#2B2B2B");
    public static SolidColorBrush Keyword(bool dark) => Brush(dark ? "#D69BD6" : "#A43A82");
    public static SolidColorBrush String(bool dark) => Brush(dark ? "#E0A184" : "#A31515");
    public static SolidColorBrush Comment(bool dark) => Brush(dark ? "#8FBF8A" : "#5E7B5A");
    public static SolidColorBrush Number(bool dark) => Brush(dark ? "#B7D5A8" : "#0A6E56");
    public static SolidColorBrush Accent(bool dark) => Brush(dark ? "#F2A9BB" : "#C25D7B");
    public static SolidColorBrush OnAccent(bool dark) => Brush(dark ? "#2F1319" : "#FFFFFF");
    public static SolidColorBrush SecondaryText(bool dark) => Brush(dark ? "#AAB2BE" : "#6C6A70");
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