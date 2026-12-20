using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Mochi.App.Theme;

internal enum BadgeTone
{
    Neutral,
    Brand,
    Success,
    Warning,
    Danger,
}

internal static class MochiPalette
{
    private static readonly PaletteSet Dark = new(
        UserBubble: Create("#3A242C"),
        UserBubbleStroke: Create("#5C3A45"),
        UserText: Create("#F7E9EC"),
        Card: Create("#222630"),
        CardStroke: Create("#353A46"),
        SubtleCard: Create("#181B22"),
        CodeBackground: Create("#181C24"),
        CodeStroke: Create("#2E3440"),
        CodeText: Create("#ECEFF4"),
        Keyword: Create("#D69BD6"),
        String: Create("#E0A184"),
        Comment: Create("#8FBF8A"),
        Number: Create("#B7D5A8"),
        Accent: Create("#F2A9BB"),
        AccentSoft: CreateArgb(0x26, "#F2A9BB"),
        OnAccent: Create("#2F1319"),
        SecondaryText: Create("#AAB2BE"),
        Success: Create("#8CE0B0"),
        SuccessSoft: CreateArgb(0x26, "#38A169"),
        Warning: Create("#F6CE7E"),
        WarningSoft: CreateArgb(0x28, "#D69E2E"),
        Error: Create("#F6B0AD"),
        ErrorSoft: CreateArgb(0x28, "#E05252"));

    private static readonly PaletteSet Light = new(
        UserBubble: Create("#F7DCE4"),
        UserBubbleStroke: Create("#EBC4D1"),
        UserText: Create("#2E2326"),
        Card: Create("#FFFFFF"),
        CardStroke: Create("#E4DED9"),
        SubtleCard: Create("#F4EFEA"),
        CodeBackground: Create("#F5F1ED"),
        CodeStroke: Create("#E7DBD1"),
        CodeText: Create("#2B2B2B"),
        Keyword: Create("#A43A82"),
        String: Create("#A31515"),
        Comment: Create("#5E7B5A"),
        Number: Create("#0A6E56"),
        Accent: Create("#C54A6E"),
        AccentSoft: CreateArgb(0x1E, "#C54A6E"),
        OnAccent: Create("#FFFFFF"),
        SecondaryText: Create("#6C6A70"),
        Success: Create("#176A46"),
        SuccessSoft: CreateArgb(0x1E, "#1F8A5B"),
        Warning: Create("#9A5B00"),
        WarningSoft: CreateArgb(0x24, "#C27803"),
        Error: Create("#A12B24"),
        ErrorSoft: CreateArgb(0x1E, "#C53A32"));

    public static SolidColorBrush UserBubble(bool dark) => (dark ? Dark : Light).UserBubble;
    public static SolidColorBrush UserBubbleStroke(bool dark) => (dark ? Dark : Light).UserBubbleStroke;
    public static SolidColorBrush UserText(bool dark) => (dark ? Dark : Light).UserText;
    public static SolidColorBrush Card(bool dark) => (dark ? Dark : Light).Card;
    public static SolidColorBrush CardStroke(bool dark) => (dark ? Dark : Light).CardStroke;
    public static SolidColorBrush SubtleCard(bool dark) => (dark ? Dark : Light).SubtleCard;
    public static SolidColorBrush CodeBackground(bool dark) => (dark ? Dark : Light).CodeBackground;
    public static SolidColorBrush CodeStroke(bool dark) => (dark ? Dark : Light).CodeStroke;
    public static SolidColorBrush CodeText(bool dark) => (dark ? Dark : Light).CodeText;
    public static SolidColorBrush Keyword(bool dark) => (dark ? Dark : Light).Keyword;
    public static SolidColorBrush String(bool dark) => (dark ? Dark : Light).String;
    public static SolidColorBrush Comment(bool dark) => (dark ? Dark : Light).Comment;
    public static SolidColorBrush Number(bool dark) => (dark ? Dark : Light).Number;
    public static SolidColorBrush Accent(bool dark) => (dark ? Dark : Light).Accent;
    public static SolidColorBrush AccentSoft(bool dark) => (dark ? Dark : Light).AccentSoft;
    public static SolidColorBrush OnAccent(bool dark) => (dark ? Dark : Light).OnAccent;
    public static SolidColorBrush SecondaryText(bool dark) => (dark ? Dark : Light).SecondaryText;
    public static SolidColorBrush Success(bool dark) => (dark ? Dark : Light).Success;
    public static SolidColorBrush SuccessSoft(bool dark) => (dark ? Dark : Light).SuccessSoft;
    public static SolidColorBrush Warning(bool dark) => (dark ? Dark : Light).Warning;
    public static SolidColorBrush WarningSoft(bool dark) => (dark ? Dark : Light).WarningSoft;
    public static SolidColorBrush Error(bool dark) => (dark ? Dark : Light).Error;
    public static SolidColorBrush ErrorSoft(bool dark) => (dark ? Dark : Light).ErrorSoft;

    private static SolidColorBrush Create(string hex) => CreateArgb(255, hex);

    private static SolidColorBrush CreateArgb(byte alpha, string hex)
    {
        var value = hex.TrimStart('#');
        var color = Color.FromArgb(
            alpha,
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
        SolidColorBrush SubtleCard,
        SolidColorBrush CodeBackground,
        SolidColorBrush CodeStroke,
        SolidColorBrush CodeText,
        SolidColorBrush Keyword,
        SolidColorBrush String,
        SolidColorBrush Comment,
        SolidColorBrush Number,
        SolidColorBrush Accent,
        SolidColorBrush AccentSoft,
        SolidColorBrush OnAccent,
        SolidColorBrush SecondaryText,
        SolidColorBrush Success,
        SolidColorBrush SuccessSoft,
        SolidColorBrush Warning,
        SolidColorBrush WarningSoft,
        SolidColorBrush Error,
        SolidColorBrush ErrorSoft);
}
