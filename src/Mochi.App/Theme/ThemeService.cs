using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mochi.App.Theme;

public sealed class ThemeService(SettingsRepository settings, ILogger<ThemeService>? logger = null) : IDisposable
{
    private readonly List<Window> _windows = [];
    private readonly UISettings _uiSettings = new();
    private readonly SystemBrushOverrides _systemOverrides = new();
    private readonly Dictionary<string, SolidColorBrush> _brushCache = new(StringComparer.Ordinal);
    private bool _overridesAttached;
    private bool _colorListenerAttached;
    private bool _disposed;

    public event Action? ThemeChanged;

    public ThemePalette Palette { get; private set; } = ThemePalette.Neutral;
    public ThemeMode Mode { get; private set; } = ThemeMode.System;
    public bool IsDark { get; private set; }
    public PaletteColors CurrentColors { get; private set; } = PaletteDefinitions.NeutralLight;
    public ElementTheme CurrentElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    public void Initialize()
    {
        Palette = settings.GetThemePalette();
        Mode = settings.GetThemeMode();
        if (!_colorListenerAttached)
        {
            _uiSettings.ColorValuesChanged += OnColorValuesChanged;
            _colorListenerAttached = true;
        }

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

    public void TogglePalette() => SetPalette(NextPalette(Palette));

    public static ThemePalette NextPalette(ThemePalette palette) => palette switch
    {
        ThemePalette.Neutral => ThemePalette.Mochi,
        ThemePalette.Mochi => ThemePalette.Fluent,
        _ => ThemePalette.Neutral,
    };

    public static string PaletteLabel(ThemePalette palette) => palette switch
    {
        ThemePalette.Neutral => "中性石墨",
        ThemePalette.Mochi => "麻薯粉",
        ThemePalette.Fluent => "原生 WinUI 3",
        _ => palette.ToString(),
    };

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

        var wantsFluent = palette == ThemePalette.Fluent;
        var overridesToggled = ToggleSystemOverrides(wantsFluent);

        CurrentColors = ResolveCurrentPalette(palette, IsDark);
        MutateResources(CurrentColors, wantsFluent);

        foreach (var window in _windows.ToList())
        {
            ApplyToWindow(window, forceThemeRefresh: overridesToggled);
        }

        if (persist)
        {
            settings.SetThemePalette(palette);
            settings.SetThemeMode(mode);
        }

        ThemeChanged?.Invoke();
    }

    public SolidColorBrush Brush(string key)
    {
        if (_brushCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (TryFindResource<SolidColorBrush>(Application.Current.Resources, key, out var brush))
        {
            _brushCache[key] = brush;
            return brush;
        }

        return new SolidColorBrush(CurrentColors.TextPrimary);
    }

    public static Brush ResolveBrush(string key)
        => TryFindResource<Brush>(Application.Current.Resources, key, out var brush)
            ? brush
            : new SolidColorBrush(Colors.Gray);

    public void ApplyNavigationChrome(Microsoft.UI.Xaml.Controls.NavigationView nav)
    {
        var isFluent = Palette == ThemePalette.Fluent;
        var contentGrid = FindNamedDescendant<Microsoft.UI.Xaml.Controls.Grid>(nav, "ContentGrid");
        if (contentGrid is not null)
        {
            contentGrid.BorderThickness = isFluent ? new Thickness(1, 1, 0, 0) : new Thickness(0);
            contentGrid.CornerRadius = isFluent ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(0);
        }
    }

    public PaletteColors PreviewPalette(ThemePalette palette, bool isDark)
        => ResolveCurrentPalette(palette, isDark);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_colorListenerAttached)
        {
            _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
            _colorListenerAttached = false;
        }

        _windows.Clear();
        _brushCache.Clear();
    }

    private void OnColorValuesChanged(UISettings sender, object args)
    {
        if (Mode == ThemeMode.System || Palette == ThemePalette.Fluent)
        {
            var window = _windows.FirstOrDefault();
            window?.DispatcherQueue.TryEnqueue(() =>
            {
                if (!_disposed)
                {
                    Apply(Palette, Mode, persist: false);
                }
            });
        }
    }

    private bool ToggleSystemOverrides(bool wantsFluent)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        if (wantsFluent)
        {
            if (!_overridesAttached)
            {
                return false;
            }

            merged.Remove(_systemOverrides.Dictionary);
            _overridesAttached = false;
            return true;
        }

        if (_overridesAttached)
        {
            return false;
        }

        merged.Add(_systemOverrides.Dictionary);
        _overridesAttached = true;
        return true;
    }

    private void ApplyToWindow(Window window, bool forceThemeRefresh = false)
    {
        if (window.Content is FrameworkElement root)
        {
            if (forceThemeRefresh)
            {
                // 增删系统画刷覆盖字典后，通过轻切 RequestedTheme 触发 {ThemeResource} 原地重算，无需重建窗口。
                root.RequestedTheme = IsDark ? ElementTheme.Light : ElementTheme.Dark;
            }

            root.RequestedTheme = CurrentElementTheme;
            try
            {
                if (root.XamlRoot is not null)
                {
                    foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot))
                    {
                        if (popup.Child is FrameworkElement child)
                        {
                            if (forceThemeRefresh)
                            {
                                child.RequestedTheme = IsDark ? ElementTheme.Light : ElementTheme.Dark;
                            }

                            child.RequestedTheme = CurrentElementTheme;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.LogDebug(ex, "更新弹出层主题失败。");
            }
        }

        try
        {
            var titleBar = window.AppWindow.TitleBar;
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                titleBar.ButtonBackgroundColor = Colors.Transparent;
                titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
                if (Palette == ThemePalette.Fluent)
                {
                    titleBar.ButtonForegroundColor = null;
                    titleBar.ButtonInactiveForegroundColor = null;
                    titleBar.ButtonHoverBackgroundColor = null;
                    titleBar.ButtonHoverForegroundColor = null;
                    titleBar.ButtonPressedBackgroundColor = null;
                    titleBar.ButtonPressedForegroundColor = null;
                }
                else
                {
                    titleBar.ButtonForegroundColor = CurrentColors.TextSecondary;
                    titleBar.ButtonInactiveForegroundColor = CurrentColors.TextMuted;
                    titleBar.ButtonHoverBackgroundColor = CurrentColors.SurfaceHover;
                    titleBar.ButtonHoverForegroundColor = CurrentColors.TextPrimary;
                    titleBar.ButtonPressedBackgroundColor = CurrentColors.SurfacePressed;
                    titleBar.ButtonPressedForegroundColor = CurrentColors.TextPrimary;
                }
            }
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "更新标题栏按钮颜色失败。");
        }
    }

    private void MutateResources(PaletteColors c, bool isFluent)
    {
        var resources = Application.Current.Resources;

        SetBrush(resources, "MochiBgBrush", c.WindowBg);
        SetBrush(resources, "MochiBgMicaBrush", c.WindowBgMica);
        SetBrush(resources, "MochiSidebarBrush", c.SidebarBg);
        SetBrush(resources, "MochiSidebarMicaBrush", c.SidebarBgMica);
        SetBrush(resources, "MochiSurfaceBrush", c.Surface);
        SetBrush(resources, "MochiSurfaceMicaBrush", c.SurfaceMica);
        SetBrush(resources, "MochiSurfaceAltBrush", c.SurfaceAlt);
        SetBrush(resources, "MochiBorderBrush", c.Border);
        SetBrush(resources, "MochiBorderStrongBrush", c.BorderStrong);
        SetBrush(resources, "MochiTextBrush", c.TextPrimary);
        SetBrush(resources, "MochiTextSecondaryBrush", c.TextSecondary);
        SetBrush(resources, "MochiTextMutedBrush", c.TextMuted);
        SetBrush(resources, "MochiAccentBrush", c.Accent);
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
        SetBrush(resources, "MochiDangerSoftBrush", c.DangerSoft);
        SetBrush(resources, "MochiInfoBrush", c.Info);
        SetBrush(resources, "MochiInfoSoftBrush", c.InfoSoft);
        SetBrush(resources, "MochiAcrylicPanelBrush", c.AcrylicPanelBg);

        // 麻薯主题渐变层（Neutral / Fluent 下渐变层全透明以完全露出 Mica）
        SetGradientStops(resources, "MochiWindowGradientBrush", c.GradientStart, c.GradientMid, c.GradientEnd);
        SetGradientStops(resources, "MochiWindowGlowPrimaryBrush", c.GlowPrimaryStart, c.GlowPrimaryMid, c.GlowPrimaryEnd);
        SetGradientStops(resources, "MochiWindowGlowSecondaryBrush", c.GlowSecondaryStart, c.GlowSecondaryEnd);

        if (!isFluent)
        {
            _systemOverrides.Apply(c);
        }
    }

    private void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        if (_brushCache.TryGetValue(key, out var cached))
        {
            cached.Color = color;
            return;
        }

        if (TryFindResource<SolidColorBrush>(resources, key, out var existing))
        {
            existing.Color = color;
            _brushCache[key] = existing;
        }
        else
        {
            var created = new SolidColorBrush(color);
            resources[key] = created;
            _brushCache[key] = created;
        }
    }

    private static void SetGradientStops(ResourceDictionary resources, string key, params Color[] colors)
    {
        if (TryFindResource<GradientBrush>(resources, key, out var brush))
        {
            var count = Math.Min(brush.GradientStops.Count, colors.Length);
            for (var i = 0; i < count; i++)
            {
                brush.GradientStops[i].Color = colors[i];
            }
        }
    }

    private static bool TryFindResource<T>(ResourceDictionary dict, string key, out T result) where T : class
    {
        if (dict.TryGetValue(key, out var val) && val is T direct)
        {
            result = direct;
            return true;
        }

        foreach (var merged in dict.MergedDictionaries)
        {
            if (TryFindResource(merged, key, out result))
            {
                return true;
            }
        }

        result = null!;
        return false;
    }

    private static T? FindNamedDescendant<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && match.Name == name)
            {
                return match;
            }

            var found = FindNamedDescendant<T>(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private PaletteColors ResolveCurrentPalette(ThemePalette palette, bool isDark)
    {
        if (palette != ThemePalette.Fluent)
        {
            return PaletteDefinitions.Resolve(palette, isDark);
        }

        try
        {
            var accent = _uiSettings.GetColorValue(isDark ? UIColorType.AccentLight2 : UIColorType.Accent);
            var hover = _uiSettings.GetColorValue(isDark ? UIColorType.AccentLight3 : UIColorType.AccentDark1);
            var pressed = _uiSettings.GetColorValue(isDark ? UIColorType.AccentLight1 : UIColorType.AccentDark2);
            return PaletteDefinitions.Resolve(palette, isDark, accent, hover, pressed);
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "读取系统强调色失败，回退默认 Fluent 配色。");
            return PaletteDefinitions.Resolve(palette, isDark);
        }
    }

    private bool IsSystemDark()
    {
        try
        {
            var bg = _uiSettings.GetColorValue(UIColorType.Background);
            var luminance = (0.299 * bg.R) + (0.587 * bg.G) + (0.114 * bg.B);
            return luminance < 128;
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "读取系统明暗模式失败，回退浅色模式。");
            return false;
        }
    }
}
