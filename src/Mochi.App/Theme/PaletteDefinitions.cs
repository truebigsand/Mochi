using Mochi.Core.Domain;
using Windows.UI;

namespace Mochi.App.Theme;

public sealed record PaletteColors(
    Color WindowBg,
    Color WindowBgMica,
    Color SidebarBg,
    Color SidebarBgMica,
    Color Surface,
    Color SurfaceMica,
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
    Color SelectionBg,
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
    Color DangerOnFill,
    Color Info,
    Color InfoSoft,
    Color OverlayBadgeBg,
    Color OverlayBadgeFg,
    Color AcrylicPanelBg,
    Color BrandMarkStart,
    Color BrandMarkEnd,
    Color BrandMarkText,
    Color GradientStart,
    Color GradientMid,
    Color GradientEnd,
    Color GlowPrimaryStart,
    Color GlowPrimaryMid,
    Color GlowPrimaryEnd,
    Color GlowSecondaryStart,
    Color GlowSecondaryEnd);

public static class PaletteDefinitions
{
    public static PaletteColors Resolve(
        ThemePalette palette,
        bool isDark,
        Color? systemAccent = null,
        Color? systemAccentHover = null,
        Color? systemAccentPressed = null)
        => (palette, isDark) switch
        {
            (ThemePalette.Neutral, false) => NeutralLight,
            (ThemePalette.Neutral, true) => NeutralDark,
            (ThemePalette.Mochi, false) => MochiLight,
            (ThemePalette.Mochi, true) => MochiDark,
            (ThemePalette.Fluent, false) => BuildFluentLight(systemAccent, systemAccentHover, systemAccentPressed),
            (ThemePalette.Fluent, true) => BuildFluentDark(systemAccent, systemAccentHover, systemAccentPressed),
            _ => NeutralLight,
        };

    private static PaletteColors BuildFluentLight(Color? sysAccent, Color? sysHover, Color? sysPressed)
    {
        var accent = sysAccent ?? Hex("#0067C0");
        var accentHover = sysHover ?? ShiftColor(accent, 0.12);
        var accentPressed = sysPressed ?? ShiftColor(accent, -0.14);
        var accentText = ContrastText(accent);
        var accentSoft = Color.FromArgb(0x22, accent.R, accent.G, accent.B);
        var selectionBg = Luminance(accent) > 0.65 ? ShiftColor(accent, -0.35) : accent;

        return new PaletteColors(
            WindowBg: Hex("#F3F3F3"),
            WindowBgMica: Hex("#00F3F3F3"),
            SidebarBg: Hex("#ECECEC"),
            SidebarBgMica: Hex("#36F9F9F9"),
            Surface: Hex("#FFFFFF"),
            SurfaceMica: Hex("#B8FFFFFF"),
            SurfaceAlt: Hex("#F9F9F9"),
            SurfaceHover: Hex("#0F000000"),
            SurfacePressed: Hex("#18000000"),
            Border: Hex("#E5E5E5"),
            BorderStrong: Hex("#CECECE"),
            TextPrimary: Hex("#1A1A1A"),
            TextSecondary: Hex("#5E5E5E"),
            TextMuted: Hex("#767676"),
            Accent: accent,
            AccentHover: accentHover,
            AccentPressed: accentPressed,
            AccentSoft: accentSoft,
            AccentText: accentText,
            SelectionBg: selectionBg,
            UserBubble: Color.FromArgb(0x26, accent.R, accent.G, accent.B),
            CodeBg: Hex("#F5F5F5"),
            CodeKeyword: Hex("#005FB8"),
            CodeString: Hex("#0F7B0F"),
            CodeComment: Hex("#6E6E6E"),
            Success: Hex("#0F7B0F"),
            SuccessSoft: Hex("#DFF6DD"),
            Warning: Hex("#9D5D00"),
            WarningSoft: Hex("#FFF4CE"),
            Danger: Hex("#C42B1C"),
            DangerHover: Hex("#A4262C"),
            DangerSoft: Hex("#FDE7E9"),
            DangerOnFill: Hex("#FFFFFF"),
            Info: Hex("#005FB8"),
            InfoSoft: Hex("#E5F1FB"),
            OverlayBadgeBg: accent,
            OverlayBadgeFg: accentText,
            AcrylicPanelBg: Hex("#B8F9F9F9"),
            BrandMarkStart: accent,
            BrandMarkEnd: ShiftColor(accent, 0.18),
            BrandMarkText: accentText,
            GradientStart: Hex("#00000000"),
            GradientMid: Hex("#00000000"),
            GradientEnd: Hex("#00000000"),
            GlowPrimaryStart: Hex("#00000000"),
            GlowPrimaryMid: Hex("#00000000"),
            GlowPrimaryEnd: Hex("#00000000"),
            GlowSecondaryStart: Hex("#00000000"),
            GlowSecondaryEnd: Hex("#00000000"));
    }

    private static PaletteColors BuildFluentDark(Color? sysAccent, Color? sysHover, Color? sysPressed)
    {
        var accent = sysAccent ?? Hex("#60CDFF");
        var accentHover = sysHover ?? ShiftColor(accent, 0.14);
        var accentPressed = sysPressed ?? ShiftColor(accent, -0.14);
        var accentText = ContrastText(accent);
        var accentSoft = Color.FromArgb(0x2E, accent.R, accent.G, accent.B);
        var selectionBg = Luminance(accent) > 0.55 ? ShiftColor(accent, -0.45) : accent;

        return new PaletteColors(
            WindowBg: Hex("#202020"),
            WindowBgMica: Hex("#00202020"),
            SidebarBg: Hex("#1C1C1C"),
            SidebarBgMica: Hex("#28202020"),
            Surface: Hex("#2B2B2B"),
            SurfaceMica: Hex("#A62B2B2B"),
            SurfaceAlt: Hex("#323232"),
            SurfaceHover: Hex("#14FFFFFF"),
            SurfacePressed: Hex("#0CFFFFFF"),
            Border: Hex("#3D3D3D"),
            BorderStrong: Hex("#4F4F4F"),
            TextPrimary: Hex("#FFFFFF"),
            TextSecondary: Hex("#CECECE"),
            TextMuted: Hex("#9E9E9E"),
            Accent: accent,
            AccentHover: accentHover,
            AccentPressed: accentPressed,
            AccentSoft: accentSoft,
            AccentText: accentText,
            SelectionBg: selectionBg,
            UserBubble: Color.FromArgb(0x36, accent.R, accent.G, accent.B),
            CodeBg: Hex("#242424"),
            CodeKeyword: Hex("#60CDFF"),
            CodeString: Hex("#6CCB5F"),
            CodeComment: Hex("#9A9A9A"),
            Success: Hex("#6CCB5F"),
            SuccessSoft: Hex("#1F3320"),
            Warning: Hex("#FCE100"),
            WarningSoft: Hex("#38311A"),
            Danger: Hex("#FF99A4"),
            DangerHover: Hex("#FFB3BC"),
            DangerSoft: Hex("#442726"),
            DangerOnFill: Hex("#1F1012"),
            Info: Hex("#60CDFF"),
            InfoSoft: Hex("#1E3240"),
            OverlayBadgeBg: accent,
            OverlayBadgeFg: accentText,
            AcrylicPanelBg: Hex("#BA2C2C2C"),
            BrandMarkStart: accent,
            BrandMarkEnd: ShiftColor(accent, -0.18),
            BrandMarkText: accentText,
            GradientStart: Hex("#00000000"),
            GradientMid: Hex("#00000000"),
            GradientEnd: Hex("#00000000"),
            GlowPrimaryStart: Hex("#00000000"),
            GlowPrimaryMid: Hex("#00000000"),
            GlowPrimaryEnd: Hex("#00000000"),
            GlowSecondaryStart: Hex("#00000000"),
            GlowSecondaryEnd: Hex("#00000000"));
    }

    private static double Luminance(Color c)
        => ((0.299 * c.R) + (0.587 * c.G) + (0.114 * c.B)) / 255.0;

    private static Color ContrastText(Color bg)
        => Luminance(bg) > 0.62 ? Hex("#141414") : Hex("#FFFFFF");

    private static Color ShiftColor(Color c, double delta)
    {
        static byte Adjust(byte channel, double d)
        {
            var next = d >= 0
                ? channel + ((255 - channel) * d)
                : channel * (1 + d);
            return (byte)Math.Clamp(Math.Round(next), 0, 255);
        }

        return Color.FromArgb(255, Adjust(c.R, delta), Adjust(c.G, delta), Adjust(c.B, delta));
    }

    public static readonly PaletteColors NeutralLight = new(
        WindowBg: Hex("#F5F5F3"),
        WindowBgMica: Hex("#24F7F7F5"),
        SidebarBg: Hex("#ECECE9"),
        SidebarBgMica: Hex("#5AEFEFED"),
        Surface: Hex("#FFFFFF"),
        SurfaceMica: Hex("#C7FFFFFF"),
        SurfaceAlt: Hex("#F0F0EC"),
        SurfaceHover: Hex("#E4E4DF"),
        SurfacePressed: Hex("#D8D7D0"),
        Border: Hex("#DCDCD6"),
        BorderStrong: Hex("#C2C1B9"),
        TextPrimary: Hex("#17181C"),
        TextSecondary: Hex("#4F535C"),
        TextMuted: Hex("#646974"),
        Accent: Hex("#1D1F24"),
        AccentHover: Hex("#31353E"),
        AccentPressed: Hex("#0F1114"),
        AccentSoft: Hex("#E6E6E1"),
        AccentText: Hex("#FFFFFF"),
        SelectionBg: Hex("#1D1F24"),
        UserBubble: Hex("#E8E8E3"),
        CodeBg: Hex("#F3F3EF"),
        CodeKeyword: Hex("#1D4ED8"),
        CodeString: Hex("#166534"),
        CodeComment: Hex("#636973"),
        Success: Hex("#1B734D"),
        SuccessSoft: Hex("#E4F3EB"),
        Warning: Hex("#9D5A07"),
        WarningSoft: Hex("#FCF0DA"),
        Danger: Hex("#BC2F36"),
        DangerHover: Hex("#9E2329"),
        DangerSoft: Hex("#FCE8E9"),
        DangerOnFill: Hex("#FFFFFF"),
        Info: Hex("#1F57CC"),
        InfoSoft: Hex("#E8F0FE"),
        OverlayBadgeBg: Hex("#1D1F24"),
        OverlayBadgeFg: Hex("#FFFFFF"),
        AcrylicPanelBg: Hex("#ADF7F7F5"),
        BrandMarkStart: Hex("#1D1F24"),
        BrandMarkEnd: Hex("#333742"),
        BrandMarkText: Hex("#FFFFFF"),
        GradientStart: Hex("#00000000"),
        GradientMid: Hex("#00000000"),
        GradientEnd: Hex("#00000000"),
        GlowPrimaryStart: Hex("#00000000"),
        GlowPrimaryMid: Hex("#00000000"),
        GlowPrimaryEnd: Hex("#00000000"),
        GlowSecondaryStart: Hex("#00000000"),
        GlowSecondaryEnd: Hex("#00000000"));

    public static readonly PaletteColors NeutralDark = new(
        WindowBg: Hex("#121316"),
        WindowBgMica: Hex("#2E101114"),
        SidebarBg: Hex("#181A1E"),
        SidebarBgMica: Hex("#5E14161B"),
        Surface: Hex("#1E2026"),
        SurfaceMica: Hex("#B8191B21"),
        SurfaceAlt: Hex("#252830"),
        SurfaceHover: Hex("#2F333D"),
        SurfacePressed: Hex("#393E4A"),
        Border: Hex("#303540"),
        BorderStrong: Hex("#464D5B"),
        TextPrimary: Hex("#EEF0F4"),
        TextSecondary: Hex("#B4BBC7"),
        TextMuted: Hex("#8A92A0"),
        Accent: Hex("#E5E8EE"),
        AccentHover: Hex("#FFFFFF"),
        AccentPressed: Hex("#C8CDD6"),
        AccentSoft: Hex("#2A2F39"),
        AccentText: Hex("#111215"),
        SelectionBg: Hex("#475569"),
        UserBubble: Hex("#282C35"),
        CodeBg: Hex("#16181D"),
        CodeKeyword: Hex("#82B8FF"),
        CodeString: Hex("#79D9A5"),
        CodeComment: Hex("#8B94A3"),
        Success: Hex("#47C48E"),
        SuccessSoft: Hex("#162F24"),
        Warning: Hex("#EBA845"),
        WarningSoft: Hex("#322514"),
        Danger: Hex("#F07176"),
        DangerHover: Hex("#F68D91"),
        DangerSoft: Hex("#341B1E"),
        DangerOnFill: Hex("#190E10"),
        Info: Hex("#73B3FF"),
        InfoSoft: Hex("#182840"),
        OverlayBadgeBg: Hex("#ECEEF2"),
        OverlayBadgeFg: Hex("#111215"),
        AcrylicPanelBg: Hex("#AD15171C"),
        BrandMarkStart: Hex("#ECEEF2"),
        BrandMarkEnd: Hex("#CFD4DD"),
        BrandMarkText: Hex("#14161A"),
        GradientStart: Hex("#00000000"),
        GradientMid: Hex("#00000000"),
        GradientEnd: Hex("#00000000"),
        GlowPrimaryStart: Hex("#00000000"),
        GlowPrimaryMid: Hex("#00000000"),
        GlowPrimaryEnd: Hex("#00000000"),
        GlowSecondaryStart: Hex("#00000000"),
        GlowSecondaryEnd: Hex("#00000000"));

    public static readonly PaletteColors MochiLight = new(
        WindowBg: Hex("#FAF5F3"),
        WindowBgMica: Hex("#1FFBF6F4"),
        SidebarBg: Hex("#F4ECEF"),
        SidebarBgMica: Hex("#6EF5EDEE"),
        Surface: Hex("#FFFFFF"),
        SurfaceMica: Hex("#D4FFFFFF"),
        SurfaceAlt: Hex("#F6EEF0"),
        SurfaceHover: Hex("#ECE0E4"),
        SurfacePressed: Hex("#E2D2D7"),
        Border: Hex("#E5D6DB"),
        BorderStrong: Hex("#CEB8BF"),
        TextPrimary: Hex("#251B1E"),
        TextSecondary: Hex("#5E4F54"),
        TextMuted: Hex("#76656B"),
        Accent: Hex("#C54A6E"),
        AccentHover: Hex("#B33F61"),
        AccentPressed: Hex("#9E3353"),
        AccentSoft: Hex("#FBE7ED"),
        AccentText: Hex("#FFFFFF"),
        SelectionBg: Hex("#C54A6E"),
        UserBubble: Hex("#F6E0E7"),
        CodeBg: Hex("#F4EFF1"),
        CodeKeyword: Hex("#9F3865"),
        CodeString: Hex("#1D6B4B"),
        CodeComment: Hex("#76676D"),
        Success: Hex("#176A46"),
        SuccessSoft: Hex("#E3F2EB"),
        Warning: Hex("#9A5B00"),
        WarningSoft: Hex("#FCF0DA"),
        Danger: Hex("#B83232"),
        DangerHover: Hex("#9C2727"),
        DangerSoft: Hex("#FCE7E7"),
        DangerOnFill: Hex("#FFFFFF"),
        Info: Hex("#225EDB"),
        InfoSoft: Hex("#E8F0FE"),
        OverlayBadgeBg: Hex("#E98CA6"),
        OverlayBadgeFg: Hex("#4A2430"),
        AcrylicPanelBg: Hex("#B8FAF2F4"),
        BrandMarkStart: Hex("#FCE7EA"),
        BrandMarkEnd: Hex("#F2A3BA"),
        BrandMarkText: Hex("#4A2430"),
        GradientStart: Hex("#ADFFF2F5"),
        GradientMid: Hex("#8CFBE8EE"),
        GradientEnd: Hex("#7DF3E0E9"),
        GlowPrimaryStart: Hex("#55C54A6E"),
        GlowPrimaryMid: Hex("#24C54A6E"),
        GlowPrimaryEnd: Hex("#00C54A6E"),
        GlowSecondaryStart: Hex("#3FF2A3BA"),
        GlowSecondaryEnd: Hex("#00F2A3BA"));

    public static readonly PaletteColors MochiDark = new(
        WindowBg: Hex("#181316"),
        WindowBgMica: Hex("#24181216"),
        SidebarBg: Hex("#1E171B"),
        SidebarBgMica: Hex("#661E171C"),
        Surface: Hex("#251E22"),
        SurfaceMica: Hex("#BF21191E"),
        SurfaceAlt: Hex("#2D2429"),
        SurfaceHover: Hex("#382D33"),
        SurfacePressed: Hex("#44373E"),
        Border: Hex("#3B3036"),
        BorderStrong: Hex("#52424A"),
        TextPrimary: Hex("#F5EDF1"),
        TextSecondary: Hex("#C7B5BD"),
        TextMuted: Hex("#A6939B"),
        Accent: Hex("#F2A9BB"),
        AccentHover: Hex("#F8C3D0"),
        AccentPressed: Hex("#E692A7"),
        AccentSoft: Hex("#3C242E"),
        AccentText: Hex("#2F1319"),
        SelectionBg: Hex("#923854"),
        UserBubble: Hex("#34252C"),
        CodeBg: Hex("#1B1519"),
        CodeKeyword: Hex("#F4A4BA"),
        CodeString: Hex("#83DBAD"),
        CodeComment: Hex("#9D8B93"),
        Success: Hex("#56CF98"),
        SuccessSoft: Hex("#183126"),
        Warning: Hex("#F0B45A"),
        WarningSoft: Hex("#332615"),
        Danger: Hex("#F2787E"),
        DangerHover: Hex("#F79499"),
        DangerSoft: Hex("#361C1F"),
        DangerOnFill: Hex("#261013"),
        Info: Hex("#7BB6FF"),
        InfoSoft: Hex("#1A2942"),
        OverlayBadgeBg: Hex("#F2A9BB"),
        OverlayBadgeFg: Hex("#2F1319"),
        AcrylicPanelBg: Hex("#B51F161B"),
        BrandMarkStart: Hex("#FCE7EA"),
        BrandMarkEnd: Hex("#F2A3BA"),
        BrandMarkText: Hex("#4A2430"),
        GradientStart: Hex("#BC3B1C2B"),
        GradientMid: Hex("#A81E1319"),
        GradientEnd: Hex("#A41B1424"),
        GlowPrimaryStart: Hex("#5CF2A9BB"),
        GlowPrimaryMid: Hex("#24F2A9BB"),
        GlowPrimaryEnd: Hex("#00F2A9BB"),
        GlowSecondaryStart: Hex("#3DC54A6E"),
        GlowSecondaryEnd: Hex("#00C54A6E"));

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
