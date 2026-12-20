using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mochi.App.Theme;

public sealed class ThemeService(SettingsRepository settings)
{
    private readonly List<Window> _windows = [];
    private readonly UISettings _uiSettings = new();

    public event Action? ThemeChanged;

    public ThemePalette Palette { get; private set; } = ThemePalette.Neutral;
    public ThemeMode Mode { get; private set; } = ThemeMode.System;
    public bool IsDark { get; private set; }
    public PaletteColors CurrentColors { get; private set; } = PaletteDefinitions.NeutralLight;

    public void Initialize()
    {
        Palette = settings.GetThemePalette();
        Mode = settings.GetThemeMode();
        _uiSettings.ColorValuesChanged += (_, _) =>
        {
            if (Mode == ThemeMode.System)
            {
                var window = _windows.FirstOrDefault();
                window?.DispatcherQueue.TryEnqueue(() => Apply(Palette, Mode, persist: false));
            }
        };
        Apply(Palette, Mode, persist: false);
    }

    public void RegisterWindow(Window window)
    {
        if (!_windows.Contains(window))
        {
            _windows.Add(window);
            window.Closed += (_, _) => _windows.Remove(window);
        }

        ApplyToWindow(window);
    }

    public void SetPalette(ThemePalette palette) => Apply(palette, Mode, persist: true);

    public void SetMode(ThemeMode mode) => Apply(Palette, mode, persist: true);

    public void TogglePalette() => SetPalette(Palette == ThemePalette.Neutral ? ThemePalette.Mochi : ThemePalette.Neutral);

    public void Apply(ThemePalette palette, ThemeMode mode, bool persist)
    {
        Palette = palette;
        Mode = mode;
        IsDark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => IsSystemDark(),
        };

        CurrentColors = PaletteDefinitions.Resolve(palette, IsDark);
        MutateResources(CurrentColors);

        foreach (var window in _windows.ToList())
        {
            ApplyToWindow(window);
        }

        if (persist)
        {
            settings.SetThemePalette(palette);
            settings.SetThemeMode(mode);
        }

        ThemeChanged?.Invoke();
    }

    public ElementTheme CurrentElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    public SolidColorBrush Brush(string key)
        => TryFindBrush(Application.Current.Resources, key, out var brush)
            ? brush
            : new SolidColorBrush(CurrentColors.TextPrimary);

    private void ApplyToWindow(Window window)
    {
        if (window.Content is FrameworkElement root)
        {
            root.RequestedTheme = CurrentElementTheme;
        }

        try
        {
            var titleBar = window.AppWindow.TitleBar;
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                titleBar.ButtonBackgroundColor = Colors.Transparent;
                titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
                titleBar.ButtonForegroundColor = CurrentColors.TextSecondary;
                titleBar.ButtonInactiveForegroundColor = CurrentColors.TextMuted;
                titleBar.ButtonHoverBackgroundColor = CurrentColors.SurfaceHover;
                titleBar.ButtonHoverForegroundColor = CurrentColors.TextPrimary;
                titleBar.ButtonPressedBackgroundColor = CurrentColors.SurfacePressed;
                titleBar.ButtonPressedForegroundColor = CurrentColors.TextPrimary;
            }
        }
        catch (Exception)
        {
        }
    }

    private static void MutateResources(PaletteColors c)
    {
        var resources = Application.Current.Resources;
        SetBrush(resources, "MochiBgBrush", c.WindowBg);
        SetBrush(resources, "MochiBgMicaBrush", c.WindowBgMica);
        SetBrush(resources, "MochiSidebarBrush", c.SidebarBg);
        SetBrush(resources, "MochiSidebarMicaBrush", c.SidebarBgMica);
        SetBrush(resources, "MochiSurfaceBrush", c.Surface);
        SetBrush(resources, "MochiSurfaceAltBrush", c.SurfaceAlt);
        SetBrush(resources, "MochiSurfaceHoverBrush", c.SurfaceHover);
        SetBrush(resources, "MochiSurfacePressedBrush", c.SurfacePressed);
        SetBrush(resources, "MochiBorderBrush", c.Border);
        SetBrush(resources, "MochiBorderStrongBrush", c.BorderStrong);
        SetBrush(resources, "MochiTextBrush", c.TextPrimary);
        SetBrush(resources, "MochiTextSecondaryBrush", c.TextSecondary);
        SetBrush(resources, "MochiTextMutedBrush", c.TextMuted);
        SetBrush(resources, "MochiAccentBrush", c.Accent);
        SetBrush(resources, "MochiAccentHoverBrush", c.AccentHover);
        SetBrush(resources, "MochiAccentPressedBrush", c.AccentPressed);
        SetBrush(resources, "MochiAccentSoftBrush", c.AccentSoft);
        SetBrush(resources, "MochiAccentTextBrush", c.AccentText);
        SetBrush(resources, "MochiUserBubbleBrush", c.UserBubble);
        SetBrush(resources, "MochiCodeBgBrush", c.CodeBg);
        SetBrush(resources, "MochiCodeKeywordBrush", c.CodeKeyword);
        SetBrush(resources, "MochiCodeStringBrush", c.CodeString);
        SetBrush(resources, "MochiCodeCommentBrush", c.CodeComment);
        SetBrush(resources, "MochiSuccessBrush", c.Success);
        SetBrush(resources, "MochiSuccessSoftBrush", c.SuccessSoft);
        SetBrush(resources, "MochiWarningBrush", c.Warning);
        SetBrush(resources, "MochiWarningSoftBrush", c.WarningSoft);
        SetBrush(resources, "MochiDangerBrush", c.Danger);
        SetBrush(resources, "MochiDangerHoverBrush", c.DangerHover);
        SetBrush(resources, "MochiDangerSoftBrush", c.DangerSoft);
        SetBrush(resources, "MochiInfoBrush", c.Info);
        SetBrush(resources, "MochiInfoSoftBrush", c.InfoSoft);
        SetBrush(resources, "MochiOverlayBadgeBgBrush", c.OverlayBadgeBg);
        SetBrush(resources, "MochiOverlayBadgeFgBrush", c.OverlayBadgeFg);
        SetBrush(resources, "MochiAcrylicPanelBrush", c.AcrylicPanelBg);

        // 原地更新系统控件色彩（不污染未定制模板的 ButtonForeground，以免干扰默认控件状态）。
        SetOrCreateBrush(resources, "TextControlBackground", c.Surface);
        SetOrCreateBrush(resources, "TextControlBackgroundPointerOver", c.Surface);
        SetOrCreateBrush(resources, "TextControlBackgroundFocused", c.Surface);
        SetOrCreateBrush(resources, "TextControlForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "TextControlForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "TextControlForegroundFocused", c.TextPrimary);
        SetOrCreateBrush(resources, "TextControlPlaceholderForeground", c.TextMuted);
        SetOrCreateBrush(resources, "TextControlPlaceholderForegroundPointerOver", c.TextMuted);
        SetOrCreateBrush(resources, "TextControlPlaceholderForegroundFocused", c.TextMuted);
        SetOrCreateBrush(resources, "TextControlBorderBrush", c.Border);
        SetOrCreateBrush(resources, "TextControlBorderBrushPointerOver", c.BorderStrong);
        SetOrCreateBrush(resources, "TextControlBorderBrushFocused", c.Accent);
        SetOrCreateBrush(resources, "TextControlSelectionHighlightColor", c.Accent);

        SetOrCreateBrush(resources, "ComboBoxBackground", c.Surface);
        SetOrCreateBrush(resources, "ComboBoxBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "ComboBoxBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "ComboBoxForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxBorderBrush", c.Border);
        SetOrCreateBrush(resources, "ComboBoxBorderBrushPointerOver", c.BorderStrong);
        SetOrCreateBrush(resources, "ComboBoxDropDownBackground", c.Surface);
        SetOrCreateBrush(resources, "ComboBoxDropDownBorderBrush", c.BorderStrong);

        SetOrCreateBrush(resources, "ContentDialogBackground", c.Surface);
        SetOrCreateBrush(resources, "ContentDialogBorderBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "ContentDialogTopOverlay", c.Surface);

        SetOrCreateBrush(resources, "MenuFlyoutPresenterBackground", c.Surface);
        SetOrCreateBrush(resources, "MenuFlyoutPresenterBorderBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "FlyoutPresenterBackground", c.Surface);
        SetOrCreateBrush(resources, "FlyoutBorderThemeBrush", c.BorderStrong);

        SetOrCreateBrush(resources, "ExpanderHeaderBackground", c.SurfaceAlt);
        SetOrCreateBrush(resources, "ExpanderContentBackground", c.Surface);
        SetOrCreateBrush(resources, "ExpanderHeaderBorderBrush", c.Border);
        SetOrCreateBrush(resources, "ExpanderContentBorderBrush", c.Border);
        SetOrCreateBrush(resources, "ExpanderChevronForeground", c.TextSecondary);

        SetOrCreateBrush(resources, "AccentFillColorDefaultBrush", c.Accent);
        SetOrCreateBrush(resources, "AccentFillColorSecondaryBrush", c.AccentHover);
        SetOrCreateBrush(resources, "AccentFillColorTertiaryBrush", c.AccentPressed);
        SetOrCreateBrush(resources, "TextOnAccentFillColorPrimaryBrush", c.AccentText);
        SetOrCreateBrush(resources, "FocusStrokeColorOuterBrush", c.Accent);
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        if (TryFindBrush(resources, key, out var existing))
        {
            existing.Color = color;
        }
        else
        {
            resources[key] = new SolidColorBrush(color);
        }
    }

    private static void SetOrCreateBrush(ResourceDictionary resources, string key, Color color)
    {
        if (resources.TryGetValue(key, out var val) && val is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            resources[key] = new SolidColorBrush(color);
        }
    }

    private static bool TryFindBrush(ResourceDictionary dict, string key, out SolidColorBrush brush)
    {
        if (dict.TryGetValue(key, out var val) && val is SolidColorBrush direct)
        {
            brush = direct;
            return true;
        }

        foreach (var merged in dict.MergedDictionaries)
        {
            if (TryFindBrush(merged, key, out brush))
            {
                return true;
            }
        }

        brush = null!;
        return false;
    }

    private bool IsSystemDark()
    {
        try
        {
            var bg = _uiSettings.GetColorValue(UIColorType.Background);
            var luminance = (0.299 * bg.R) + (0.587 * bg.G) + (0.114 * bg.B);
            return luminance < 128;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
