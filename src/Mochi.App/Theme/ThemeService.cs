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
                titleBar.ButtonPressedBackgroundColor = CurrentColors.Border;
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
        SetBrush(resources, "MochiSidebarBrush", c.SidebarBg);
        SetBrush(resources, "MochiSurfaceBrush", c.Surface);
        SetBrush(resources, "MochiSurfaceAltBrush", c.SurfaceAlt);
        SetBrush(resources, "MochiSurfaceHoverBrush", c.SurfaceHover);
        SetBrush(resources, "MochiBorderBrush", c.Border);
        SetBrush(resources, "MochiBorderStrongBrush", c.BorderStrong);
        SetBrush(resources, "MochiTextBrush", c.TextPrimary);
        SetBrush(resources, "MochiTextSecondaryBrush", c.TextSecondary);
        SetBrush(resources, "MochiTextMutedBrush", c.TextMuted);
        SetBrush(resources, "MochiAccentBrush", c.Accent);
        SetBrush(resources, "MochiAccentHoverBrush", c.AccentHover);
        SetBrush(resources, "MochiAccentSoftBrush", c.AccentSoft);
        SetBrush(resources, "MochiAccentTextBrush", c.AccentText);
        SetBrush(resources, "MochiUserBubbleBrush", c.UserBubble);
        SetBrush(resources, "MochiCodeBgBrush", c.CodeBg);
        SetBrush(resources, "MochiSuccessBrush", c.Success);
        SetBrush(resources, "MochiSuccessSoftBrush", c.SuccessSoft);
        SetBrush(resources, "MochiWarningBrush", c.Warning);
        SetBrush(resources, "MochiWarningSoftBrush", c.WarningSoft);
        SetBrush(resources, "MochiDangerBrush", c.Danger);
        SetBrush(resources, "MochiDangerSoftBrush", c.DangerSoft);
        SetBrush(resources, "MochiInfoBrush", c.Info);
        SetBrush(resources, "MochiInfoSoftBrush", c.InfoSoft);
        SetBrush(resources, "MochiOverlayBadgeBgBrush", c.OverlayBadgeBg);
        SetBrush(resources, "MochiOverlayBadgeFgBrush", c.OverlayBadgeFg);

        resources["TextControlBackground"] = new SolidColorBrush(c.Surface);
        resources["TextControlBackgroundPointerOver"] = new SolidColorBrush(c.Surface);
        resources["TextControlBackgroundFocused"] = new SolidColorBrush(c.Surface);
        resources["TextControlForeground"] = new SolidColorBrush(c.TextPrimary);
        resources["TextControlBorderBrush"] = new SolidColorBrush(c.Border);
        resources["TextControlBorderBrushPointerOver"] = new SolidColorBrush(c.BorderStrong);
        resources["TextControlBorderBrushFocused"] = new SolidColorBrush(c.Accent);
        resources["TextControlSelectionHighlightColor"] = new SolidColorBrush(c.Accent);
        resources["ButtonBackground"] = new SolidColorBrush(c.Surface);
        resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(c.SurfaceHover);
        resources["ButtonBackgroundPressed"] = new SolidColorBrush(c.Border);
        resources["ButtonForeground"] = new SolidColorBrush(c.TextPrimary);
        resources["ButtonBorderBrush"] = new SolidColorBrush(c.Border);
        resources["ContentDialogBackground"] = new SolidColorBrush(c.Surface);
        resources["ContentDialogBorderBrush"] = new SolidColorBrush(c.BorderStrong);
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
