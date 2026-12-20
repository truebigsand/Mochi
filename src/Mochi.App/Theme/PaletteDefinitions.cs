using Mochi.Core.Domain;
using Windows.UI;

namespace Mochi.App.Theme;

public sealed record PaletteColors(
    Color WindowBg,
    Color SidebarBg,
    Color Surface,
    Color SurfaceAlt,
    Color SurfaceHover,
    Color Border,
    Color BorderStrong,
    Color TextPrimary,
    Color TextSecondary,
    Color TextMuted,
    Color Accent,
    Color AccentHover,
    Color AccentSoft,
    Color AccentText,
    Color UserBubble,
    Color CodeBg,
    Color Success,
    Color SuccessSoft,
    Color Warning,
    Color WarningSoft,
    Color Danger,
    Color DangerSoft,
    Color Info,
    Color InfoSoft,
    Color OverlayBadgeBg,
    Color OverlayBadgeFg);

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
        SidebarBg: Hex("#EFEFED"),
        Surface: Hex("#FFFFFF"),
        SurfaceAlt: Hex("#F2F2EF"),
        SurfaceHover: Hex("#EAEAE6"),
        Border: Hex("#E3E3DE"),
        BorderStrong: Hex("#CFCEC8"),
        TextPrimary: Hex("#17181C"),
        TextSecondary: Hex("#5F636B"),
        TextMuted: Hex("#8B8F97"),
        Accent: Hex("#1D1F24"),
        AccentHover: Hex("#32363E"),
        AccentSoft: Hex("#EAEAE6"),
        AccentText: Hex("#FFFFFF"),
        UserBubble: Hex("#ECECE8"),
        CodeBg: Hex("#F4F4F1"),
        Success: Hex("#1F7A53"),
        SuccessSoft: Hex("#E6F4EC"),
        Warning: Hex("#A8620A"),
        WarningSoft: Hex("#FDF2DF"),
        Danger: Hex("#C0343A"),
        DangerSoft: Hex("#FCEAEA"),
        Info: Hex("#2563EB"),
        InfoSoft: Hex("#EBF2FE"),
        OverlayBadgeBg: Hex("#1D1F24"),
        OverlayBadgeFg: Hex("#FFFFFF"));

    public static readonly PaletteColors NeutralDark = new(
        WindowBg: Hex("#111215"),
        SidebarBg: Hex("#16181C"),
        Surface: Hex("#1A1C21"),
        SurfaceAlt: Hex("#21242A"),
        SurfaceHover: Hex("#282C34"),
        Border: Hex("#2A2E36"),
        BorderStrong: Hex("#3A3F4A"),
        TextPrimary: Hex("#ECEEF2"),
        TextSecondary: Hex("#A1A7B3"),
        TextMuted: Hex("#6E7480"),
        Accent: Hex("#E4E7EC"),
        AccentHover: Hex("#FFFFFF"),
        AccentSoft: Hex("#262A32"),
        AccentText: Hex("#111215"),
        UserBubble: Hex("#23262D"),
        CodeBg: Hex("#15171B"),
        Success: Hex("#3FB682"),
        SuccessSoft: Hex("#142A20"),
        Warning: Hex("#E5A03D"),
        WarningSoft: Hex("#2D2312"),
        Danger: Hex("#EB656A"),
        DangerSoft: Hex("#2E191B"),
        Info: Hex("#60A5FA"),
        InfoSoft: Hex("#17253B"),
        OverlayBadgeBg: Hex("#ECEEF2"),
        OverlayBadgeFg: Hex("#111215"));

    public static readonly PaletteColors MochiLight = new(
        WindowBg: Hex("#FBF8F7"),
        SidebarBg: Hex("#F4EFEF"),
        Surface: Hex("#FFFFFF"),
        SurfaceAlt: Hex("#F7F1F2"),
        SurfaceHover: Hex("#EFE6E8"),
        Border: Hex("#E9DFE1"),
        BorderStrong: Hex("#D8C7CB"),
        TextPrimary: Hex("#241D20"),
        TextSecondary: Hex("#6B5D62"),
        TextMuted: Hex("#98888E"),
        Accent: Hex("#C85A77"),
        AccentHover: Hex("#B24A66"),
        AccentSoft: Hex("#FBEAF0"),
        AccentText: Hex("#FFFFFF"),
        UserBubble: Hex("#F8EDF0"),
        CodeBg: Hex("#F5F1F2"),
        Success: Hex("#1F7A53"),
        SuccessSoft: Hex("#E6F4EC"),
        Warning: Hex("#A8620A"),
        WarningSoft: Hex("#FDF2DF"),
        Danger: Hex("#C0343A"),
        DangerSoft: Hex("#FCEAEA"),
        Info: Hex("#2563EB"),
        InfoSoft: Hex("#EBF2FE"),
        OverlayBadgeBg: Hex("#D97791"),
        OverlayBadgeFg: Hex("#FFFFFF"));

    public static readonly PaletteColors MochiDark = new(
        WindowBg: Hex("#161214"),
        SidebarBg: Hex("#1C1719"),
        Surface: Hex("#221C1F"),
        SurfaceAlt: Hex("#292226"),
        SurfaceHover: Hex("#32292E"),
        Border: Hex("#352B30"),
        BorderStrong: Hex("#4A3B42"),
        TextPrimary: Hex("#F4ECEF"),
        TextSecondary: Hex("#B8A7AD"),
        TextMuted: Hex("#847379"),
        Accent: Hex("#E489A2"),
        AccentHover: Hex("#F0A1B6"),
        AccentSoft: Hex("#39232B"),
        AccentText: Hex("#1A1014"),
        UserBubble: Hex("#2F2429"),
        CodeBg: Hex("#1A1517"),
        Success: Hex("#45BF8A"),
        SuccessSoft: Hex("#162E23"),
        Warning: Hex("#E6A445"),
        WarningSoft: Hex("#302414"),
        Danger: Hex("#EE6F74"),
        DangerSoft: Hex("#331A1D"),
        Info: Hex("#72AEFA"),
        InfoSoft: Hex("#18273E"),
        OverlayBadgeBg: Hex("#E489A2"),
        OverlayBadgeFg: Hex("#1A1014"));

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
