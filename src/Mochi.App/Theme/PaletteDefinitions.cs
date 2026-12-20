using Mochi.Core.Domain;
using Windows.UI;

namespace Mochi.App.Theme;

public sealed record PaletteColors(
    Color WindowBg,
    Color WindowBgMica,
    Color SidebarBg,
    Color SidebarBgMica,
    Color Surface,
    Color SurfaceAlt,
    Color SurfaceHover,
    Color SurfacePressed,
    Color Border,
    Color BorderStrong,
    Color TextPrimary,
    Color TextSecondary,
    Color TextMuted,
    Color Accent,
    Color AccentHover,
    Color AccentPressed,
    Color AccentSoft,
    Color AccentText,
    Color UserBubble,
    Color CodeBg,
    Color CodeKeyword,
    Color CodeString,
    Color CodeComment,
    Color Success,
    Color SuccessSoft,
    Color Warning,
    Color WarningSoft,
    Color Danger,
    Color DangerHover,
    Color DangerSoft,
    Color Info,
    Color InfoSoft,
    Color OverlayBadgeBg,
    Color OverlayBadgeFg,
    Color AcrylicPanelBg);

public static class PaletteDefinitions
{
    public static PaletteColors Resolve(ThemePalette palette, bool isDark)
        => (palette, isDark) switch
        {
            (ThemePalette.Neutral, false) => NeutralLight,
            (ThemePalette.Neutral, true) => NeutralDark,
            (ThemePalette.Mochi, false) => MochiLight,
            (ThemePalette.Mochi, true) => MochiDark,
            _ => NeutralLight,
        };

    public static readonly PaletteColors NeutralLight = new(
        WindowBg: Hex("#F7F7F5"),
        WindowBgMica: Hex("#F7F7F7F5"),
        SidebarBg: Hex("#EFEFED"),
        SidebarBgMica: Hex("#DFEFEFED"),
        Surface: Hex("#FFFFFF"),
        SurfaceAlt: Hex("#F2F2EF"),
        SurfaceHover: Hex("#E7E7E2"),
        SurfacePressed: Hex("#DCDBD5"),
        Border: Hex("#E2E2DC"),
        BorderStrong: Hex("#C9C8C1"),
        TextPrimary: Hex("#17181C"),
        TextSecondary: Hex("#595D66"),
        TextMuted: Hex("#7D828C"),
        Accent: Hex("#1D1F24"),
        AccentHover: Hex("#31353E"),
        AccentPressed: Hex("#0F1114"),
        AccentSoft: Hex("#E8E8E4"),
        AccentText: Hex("#FFFFFF"),
        UserBubble: Hex("#EBEBE6"),
        CodeBg: Hex("#F4F4F0"),
        CodeKeyword: Hex("#1D4ED8"),
        CodeString: Hex("#166534"),
        CodeComment: Hex("#6B7280"),
        Success: Hex("#1B734D"),
        SuccessSoft: Hex("#E4F3EB"),
        Warning: Hex("#9D5A07"),
        WarningSoft: Hex("#FCF0DA"),
        Danger: Hex("#BC2F36"),
        DangerHover: Hex("#A1252B"),
        DangerSoft: Hex("#FCE8E9"),
        Info: Hex("#225EDB"),
        InfoSoft: Hex("#E8F0FE"),
        OverlayBadgeBg: Hex("#1D1F24"),
        OverlayBadgeFg: Hex("#FFFFFF"),
        AcrylicPanelBg: Hex("#E6F7F7F5"));

    public static readonly PaletteColors NeutralDark = new(
        WindowBg: Hex("#111215"),
        WindowBgMica: Hex("#F7111215"),
        SidebarBg: Hex("#16181C"),
        SidebarBgMica: Hex("#DF16181C"),
        Surface: Hex("#1A1C21"),
        SurfaceAlt: Hex("#21242B"),
        SurfaceHover: Hex("#292D36"),
        SurfacePressed: Hex("#323742"),
        Border: Hex("#2B2F38"),
        BorderStrong: Hex("#3C424E"),
        TextPrimary: Hex("#ECEEF2"),
        TextSecondary: Hex("#A3AAB6"),
        TextMuted: Hex("#727986"),
        Accent: Hex("#E5E8EE"),
        AccentHover: Hex("#FFFFFF"),
        AccentPressed: Hex("#C8CDD6"),
        AccentSoft: Hex("#262B34"),
        AccentText: Hex("#111215"),
        UserBubble: Hex("#23272F"),
        CodeBg: Hex("#15171C"),
        CodeKeyword: Hex("#7CB3FF"),
        CodeString: Hex("#72D6A0"),
        CodeComment: Hex("#7A8291"),
        Success: Hex("#43BD88"),
        SuccessSoft: Hex("#142B21"),
        Warning: Hex("#E8A440"),
        WarningSoft: Hex("#2F2413"),
        Danger: Hex("#EE696E"),
        DangerHover: Hex("#F58589"),
        DangerSoft: Hex("#31191C"),
        Info: Hex("#6AAEFF"),
        InfoSoft: Hex("#17263D"),
        OverlayBadgeBg: Hex("#ECEEF2"),
        OverlayBadgeFg: Hex("#111215"),
        AcrylicPanelBg: Hex("#E616181C"));

    public static readonly PaletteColors MochiLight = new(
        WindowBg: Hex("#FBF7F6"),
        WindowBgMica: Hex("#F7FBF7F6"),
        SidebarBg: Hex("#F3ECEE"),
        SidebarBgMica: Hex("#DFF3ECEE"),
        Surface: Hex("#FFFFFF"),
        SurfaceAlt: Hex("#F7F0F2"),
        SurfaceHover: Hex("#EEE3E6"),
        SurfacePressed: Hex("#E4D5D9"),
        Border: Hex("#E8DCE0"),
        BorderStrong: Hex("#D4C1C6"),
        TextPrimary: Hex("#241C1F"),
        TextSecondary: Hex("#68595E"),
        TextMuted: Hex("#8F7F85"),
        Accent: Hex("#C65372"),
        AccentHover: Hex("#B04462"),
        AccentPressed: Hex("#963751"),
        AccentSoft: Hex("#FBE8EE"),
        AccentText: Hex("#FFFFFF"),
        UserBubble: Hex("#F7EBEE"),
        CodeBg: Hex("#F5F0F2"),
        CodeKeyword: Hex("#9D3B68"),
        CodeString: Hex("#1E6F4E"),
        CodeComment: Hex("#7F7076"),
        Success: Hex("#1B734D"),
        SuccessSoft: Hex("#E4F3EB"),
        Warning: Hex("#9D5A07"),
        WarningSoft: Hex("#FCF0DA"),
        Danger: Hex("#BC2F36"),
        DangerHover: Hex("#A1252B"),
        DangerSoft: Hex("#FCE8E9"),
        Info: Hex("#225EDB"),
        InfoSoft: Hex("#E8F0FE"),
        OverlayBadgeBg: Hex("#D26985"),
        OverlayBadgeFg: Hex("#FFFFFF"),
        AcrylicPanelBg: Hex("#E6FBF7F6"));

    public static readonly PaletteColors MochiDark = new(
        WindowBg: Hex("#161214"),
        WindowBgMica: Hex("#F7161214"),
        SidebarBg: Hex("#1D171A"),
        SidebarBgMica: Hex("#DF1D171A"),
        Surface: Hex("#231D20"),
        SurfaceAlt: Hex("#2B2327"),
        SurfaceHover: Hex("#352B30"),
        SurfacePressed: Hex("#40343A"),
        Border: Hex("#362C31"),
        BorderStrong: Hex("#4C3D44"),
        TextPrimary: Hex("#F4ECF0"),
        TextSecondary: Hex("#BAA9B0"),
        TextMuted: Hex("#88777E"),
        Accent: Hex("#E68BA5"),
        AccentHover: Hex("#F2A5BB"),
        AccentPressed: Hex("#CF718B"),
        AccentSoft: Hex("#3A232C"),
        AccentText: Hex("#1A1014"),
        UserBubble: Hex("#30252A"),
        CodeBg: Hex("#191417"),
        CodeKeyword: Hex("#F29AB4"),
        CodeString: Hex("#78D4A4"),
        CodeComment: Hex("#8A7980"),
        Success: Hex("#45BF8A"),
        SuccessSoft: Hex("#162E23"),
        Warning: Hex("#E8A746"),
        WarningSoft: Hex("#302414"),
        Danger: Hex("#F07177"),
        DangerHover: Hex("#F68D92"),
        DangerSoft: Hex("#341A1D"),
        Info: Hex("#74B1FB"),
        InfoSoft: Hex("#18273E"),
        OverlayBadgeBg: Hex("#E68BA5"),
        OverlayBadgeFg: Hex("#1A1014"),
        AcrylicPanelBg: Hex("#E61D171A"));

    private static Color Hex(string value)
    {
        var raw = value.TrimStart('#');
        byte a = 255;
        var offset = 0;
        if (raw.Length == 8)
        {
            a = Convert.ToByte(raw[..2], 16);
            offset = 2;
        }

        var r = Convert.ToByte(raw.Substring(offset, 2), 16);
        var g = Convert.ToByte(raw.Substring(offset + 2, 2), 16);
        var b = Convert.ToByte(raw.Substring(offset + 4, 2), 16);
        return Color.FromArgb(a, r, g, b);
    }
}
