using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Mochi.App.Controls;

internal static class MochiPalette
{
    private static readonly PaletteSet Dark = new(
        UserBubble: Create("#3A242C"),
        UserBubbleStroke: Create("#5C3A45"),
        UserText: Create("#F7E9EC"),
        Card: Create("#252933"),
        CardStroke: Create("#3C414D"),
        CodeBackground: Create("#1D2129"),
        CodeStroke: Create("#343A47"),
        CodeText: Create("#ECEFF4"),
        Keyword: Create("#D69BD6"),
        String: Create("#E0A184"),
        Comment: Create("#8FBF8A"),
        Number: Create("#B7D5A8"),
        Accent: Create("#F2A9BB"),
        OnAccent: Create("#2F1319"),
        SecondaryText: Create("#AAB2BE"),
        Error: Create("#F2B8B5"));

    private static readonly PaletteSet Light = new(
        UserBubble: Create("#F7DCE4"),
        UserBubbleStroke: Create("#EBC4D1"),
        UserText: Create("#2E2326"),
        Card: Create("#FFFFFF"),
        CardStroke: Create("#E4DED9"),
        CodeBackground: Create("#F5F1ED"),
        CodeStroke: Create("#E7DBD1"),
        CodeText: Create("#2B2B2B"),
        Keyword: Create("#A43A82"),
        String: Create("#A31515"),
        Comment: Create("#5E7B5A"),
        Number: Create("#0A6E56"),
        Accent: Create("#C54A6E"),
        OnAccent: Create("#FFFFFF"),
        SecondaryText: Create("#6C6A70"),
        Error: Create("#B3261E"));

    public static SolidColorBrush UserBubble(bool dark) => (dark ? Dark : Light).UserBubble;
    public static SolidColorBrush UserBubbleStroke(bool dark) => (dark ? Dark : Light).UserBubbleStroke;
    public static SolidColorBrush UserText(bool dark) => (dark ? Dark : Light).UserText;
    public static SolidColorBrush Card(bool dark) => (dark ? Dark : Light).Card;
    public static SolidColorBrush CardStroke(bool dark) => (dark ? Dark : Light).CardStroke;
    public static SolidColorBrush CodeBackground(bool dark) => (dark ? Dark : Light).CodeBackground;
    public static SolidColorBrush CodeStroke(bool dark) => (dark ? Dark : Light).CodeStroke;
    public static SolidColorBrush CodeText(bool dark) => (dark ? Dark : Light).CodeText;
    public static SolidColorBrush Keyword(bool dark) => (dark ? Dark : Light).Keyword;
    public static SolidColorBrush String(bool dark) => (dark ? Dark : Light).String;
    public static SolidColorBrush Comment(bool dark) => (dark ? Dark : Light).Comment;
    public static SolidColorBrush Number(bool dark) => (dark ? Dark : Light).Number;
    public static SolidColorBrush Accent(bool dark) => (dark ? Dark : Light).Accent;
    public static SolidColorBrush OnAccent(bool dark) => (dark ? Dark : Light).OnAccent;
    public static SolidColorBrush SecondaryText(bool dark) => (dark ? Dark : Light).SecondaryText;
    public static SolidColorBrush Error(bool dark) => (dark ? Dark : Light).Error;

    private static SolidColorBrush Create(string hex)
    {
        var value = hex.TrimStart('#');
        var color = Color.FromArgb(
            255,
            Convert.ToByte(value[..2], 16),
            Convert.ToByte(value[2..4], 16),
            Convert.ToByte(value[4..6], 16));
        return new SolidColorBrush(color);
    }

    private sealed record PaletteSet(
        SolidColorBrush UserBubble,
        SolidColorBrush UserBubbleStroke,
        SolidColorBrush UserText,
        SolidColorBrush Card,
        SolidColorBrush CardStroke,
        SolidColorBrush CodeBackground,
        SolidColorBrush CodeStroke,
        SolidColorBrush CodeText,
        SolidColorBrush Keyword,
        SolidColorBrush String,
        SolidColorBrush Comment,
        SolidColorBrush Number,
        SolidColorBrush Accent,
        SolidColorBrush OnAccent,
        SolidColorBrush SecondaryText,
        SolidColorBrush Error);
}
