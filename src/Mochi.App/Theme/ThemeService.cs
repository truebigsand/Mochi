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
    private readonly ResourceDictionary _customSystemOverrides = new();
    private readonly Dictionary<string, SolidColorBrush> _ownedSystemBrushes = new(StringComparer.Ordinal);
    private bool _overridesAttached;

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
            if (Mode == ThemeMode.System || Palette == ThemePalette.Fluent)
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

    private bool ToggleSystemOverrides(bool wantsFluent)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        if (wantsFluent)
        {
            if (!_overridesAttached)
            {
                return false;
            }

            merged.Remove(_customSystemOverrides);
            _overridesAttached = false;
            return true;
        }

        if (_overridesAttached)
        {
            return false;
        }

        merged.Add(_customSystemOverrides);
        _overridesAttached = true;
        return true;
    }

    public ElementTheme CurrentElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    public SolidColorBrush Brush(string key)
        => TryFindResource<SolidColorBrush>(Application.Current.Resources, key, out var brush)
            ? brush
            : new SolidColorBrush(CurrentColors.TextPrimary);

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
                            child.RequestedTheme = CurrentElementTheme;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        try
        {
            var titleBar = window.AppWindow.TitleBar;
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                if (Palette == ThemePalette.Fluent)
                {
                    titleBar.ButtonBackgroundColor = Colors.Transparent;
                    titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
                    titleBar.ButtonForegroundColor = null;
                    titleBar.ButtonInactiveForegroundColor = null;
                    titleBar.ButtonHoverBackgroundColor = null;
                    titleBar.ButtonHoverForegroundColor = null;
                    titleBar.ButtonPressedBackgroundColor = null;
                    titleBar.ButtonPressedForegroundColor = null;
                }
                else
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
        }
        catch (Exception)
        {
        }
    }

    private void MutateResources(PaletteColors c, bool isFluent)
    {
        var resources = Application.Current.Resources;

        // 自定义语义色令牌（原地更新 SolidColorBrush.Color）
        SetBrush(resources, "MochiBgBrush", c.WindowBg);
        SetBrush(resources, "MochiBgMicaBrush", c.WindowBgMica);
        SetBrush(resources, "MochiSidebarBrush", c.SidebarBg);
        SetBrush(resources, "MochiSidebarMicaBrush", c.SidebarBgMica);
        SetBrush(resources, "MochiSurfaceBrush", c.Surface);
        SetBrush(resources, "MochiSurfaceMicaBrush", c.SurfaceMica);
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
        SetBrush(resources, "MochiDangerOnFillBrush", c.DangerOnFill);
        SetBrush(resources, "MochiInfoBrush", c.Info);
        SetBrush(resources, "MochiInfoSoftBrush", c.InfoSoft);
        SetBrush(resources, "MochiOverlayBadgeBgBrush", c.OverlayBadgeBg);
        SetBrush(resources, "MochiOverlayBadgeFgBrush", c.OverlayBadgeFg);
        SetBrush(resources, "MochiAcrylicPanelBrush", c.AcrylicPanelBg);

        // 品牌徽标与麻薯主题渐变层（Neutral / Fluent 下渐变层全透明以完全露出 Mica）
        SetBrush(resources, "MochiBrandMarkTextBrush", c.BrandMarkText);
        SetGradientStops(resources, "MochiBrandMarkBrush", c.BrandMarkStart, c.BrandMarkEnd);
        SetGradientStops(resources, "MochiWindowGradientBrush", c.GradientStart, c.GradientMid, c.GradientEnd);
        SetGradientStops(resources, "MochiWindowGlowPrimaryBrush", c.GlowPrimaryStart, c.GlowPrimaryMid, c.GlowPrimaryEnd);
        SetGradientStops(resources, "MochiWindowGlowSecondaryBrush", c.GlowSecondaryStart, c.GlowSecondaryEnd);

        // 自定义主题下写入语义画刷与系统控件覆盖；Fluent 主题直接保留 WinUI 3 generic.xaml 原生主题字典。
        var navActiveBg = isFluent
            ? Color.FromArgb(IsDark ? (byte)0x10 : (byte)0x0D, IsDark ? (byte)0xFF : (byte)0x00, IsDark ? (byte)0xFF : (byte)0x00, IsDark ? (byte)0xFF : (byte)0x00)
            : c.SurfaceHover;
        var contentPaneBg = isFluent
            ? (IsDark ? Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF))
            : Colors.Transparent;
        var contentPaneBorder = isFluent
            ? (IsDark ? Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x16, 0x00, 0x00, 0x00))
            : c.Border;
        var paneBg = isFluent ? Colors.Transparent : c.SidebarBgMica;

        SetBrush(resources, "MochiNavActiveBgBrush", navActiveBg);
        SetBrush(resources, "MochiContentPaneBgBrush", contentPaneBg);
        SetBrush(resources, "MochiContentPaneBorderBrush", isFluent ? contentPaneBorder : Colors.Transparent);

        if (isFluent)
        {
            return;
        }

        var sys = _customSystemOverrides;
        var transparentHover = Color.FromArgb(0, c.SurfaceHover.R, c.SurfaceHover.G, c.SurfaceHover.B);

        // 原生按钮全状态画刷（AccentButton / DefaultButton / SubtleButton），避免悬停往返后文字滞留。
        SetOrCreateBrush(sys, "AccentButtonBackground", c.Accent);
        SetOrCreateBrush(sys, "AccentButtonBackgroundPointerOver", c.AccentHover);
        SetOrCreateBrush(sys, "AccentButtonBackgroundPressed", c.AccentPressed);
        SetOrCreateBrush(sys, "AccentButtonBackgroundDisabled", c.SurfaceAlt);
        SetOrCreateBrush(sys, "AccentButtonBorderBrush", c.Accent);
        SetOrCreateBrush(sys, "AccentButtonBorderBrushPointerOver", c.AccentHover);
        SetOrCreateBrush(sys, "AccentButtonBorderBrushPressed", c.AccentPressed);
        SetOrCreateBrush(sys, "AccentButtonBorderBrushDisabled", c.Border);
        SetOrCreateBrush(sys, "AccentButtonForeground", c.AccentText);
        SetOrCreateBrush(sys, "AccentButtonForegroundPointerOver", c.AccentText);
        SetOrCreateBrush(sys, "AccentButtonForegroundPressed", c.AccentText);
        SetOrCreateBrush(sys, "AccentButtonForegroundDisabled", c.TextMuted);

        SetOrCreateBrush(sys, "ButtonBackground", c.Surface);
        SetOrCreateBrush(sys, "ButtonBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "ButtonBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "ButtonBackgroundDisabled", c.SurfaceAlt);
        SetOrCreateBrush(sys, "ButtonBorderBrush", c.Border);
        SetOrCreateBrush(sys, "ButtonBorderBrushPointerOver", c.BorderStrong);
        SetOrCreateBrush(sys, "ButtonBorderBrushPressed", c.BorderStrong);
        SetOrCreateBrush(sys, "ButtonBorderBrushDisabled", c.Border);
        SetOrCreateBrush(sys, "ButtonForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "ButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "ButtonForegroundDisabled", c.TextMuted);

        SetOrCreateBrush(sys, "SubtleButtonBackground", transparentHover);
        SetOrCreateBrush(sys, "SubtleButtonBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "SubtleButtonBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "SubtleButtonBackgroundDisabled", Colors.Transparent);
        SetOrCreateBrush(sys, "SubtleButtonBorderBrush", Colors.Transparent);
        SetOrCreateBrush(sys, "SubtleButtonBorderBrushPointerOver", Colors.Transparent);
        SetOrCreateBrush(sys, "SubtleButtonBorderBrushPressed", Colors.Transparent);
        SetOrCreateBrush(sys, "SubtleButtonBorderBrushDisabled", Colors.Transparent);
        SetOrCreateBrush(sys, "SubtleButtonForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "SubtleButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "SubtleButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "SubtleButtonForegroundDisabled", c.TextMuted);

        SetOrCreateBrush(sys, "CardBackgroundFillColorDefaultBrush", c.Surface);
        SetOrCreateBrush(sys, "CardStrokeColorDefaultBrush", c.Border);
        SetOrCreateBrush(sys, "DividerStrokeColorDefaultBrush", c.Border);
        SetOrCreateBrush(sys, "SystemFillColorCriticalBrush", c.Danger);

        SetOrCreateBrush(sys, "NavigationViewExpandedPaneBackground", paneBg);
        SetOrCreateBrush(sys, "NavigationViewDefaultPaneBackground", paneBg);
        SetOrCreateBrush(sys, "NavigationViewTopPaneBackground", Colors.Transparent);
        SetOrCreateBrush(sys, "NavigationViewContentBackground", contentPaneBg);
        SetOrCreateBrush(sys, "NavigationViewContentGridBorderBrush", contentPaneBorder);
        SetOrCreateBrush(sys, "NavigationViewSelectionIndicatorForeground", c.Accent);
        SetOrCreateBrush(sys, "NavigationViewItemBackground", Colors.Transparent);
        SetOrCreateBrush(sys, "NavigationViewItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "NavigationViewItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "NavigationViewItemBackgroundDisabled", Colors.Transparent);
        SetOrCreateBrush(sys, "NavigationViewItemBackgroundSelected", navActiveBg);
        SetOrCreateBrush(sys, "NavigationViewItemBackgroundSelectedPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "NavigationViewItemBackgroundSelectedPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "NavigationViewItemBackgroundSelectedDisabled", navActiveBg);
        SetOrCreateBrush(sys, "NavigationViewItemForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "NavigationViewItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "NavigationViewItemForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "NavigationViewItemForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "NavigationViewItemForegroundSelected", c.TextPrimary);
        SetOrCreateBrush(sys, "NavigationViewItemForegroundSelectedPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "NavigationViewItemForegroundSelectedPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "NavigationViewItemForegroundSelectedDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "NavigationViewItemHeaderForeground", c.TextMuted);
        SetOrCreateBrush(sys, "NavigationViewItemSeparatorForeground", c.Border);

        SetOrCreateBrush(sys, "SelectorBarItemPillFill", c.Accent);
        SetOrCreateBrush(sys, "SelectorBarItemDisabledPillFill", c.BorderStrong);
        SetOrCreateBrush(sys, "SelectorBarItemForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "SelectorBarItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "SelectorBarItemForegroundSelected", c.TextPrimary);
        SetOrCreateBrush(sys, "SelectorBarItemForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "SelectorBarItemForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "SelectorBarItemBackground", Colors.Transparent);
        SetOrCreateBrush(sys, "SelectorBarItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "SelectorBarItemBackgroundSelected", Colors.Transparent);
        SetOrCreateBrush(sys, "SelectorBarItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "SelectorBarItemBackgroundDisabled", Colors.Transparent);

        // 通用文本与系统强调色（不污染未定制模板的 ButtonForeground / ButtonBackground）
        SetOrCreateBrush(sys, "TextFillColorPrimaryBrush", c.TextPrimary);
        SetOrCreateBrush(sys, "TextFillColorSecondaryBrush", c.TextSecondary);
        SetOrCreateBrush(sys, "TextFillColorTertiaryBrush", c.TextMuted);
        SetOrCreateBrush(sys, "TextFillColorDisabledBrush", c.TextMuted);
        SetOrCreateBrush(sys, "SystemControlForegroundBaseHighBrush", c.TextPrimary);
        SetOrCreateBrush(sys, "SystemControlForegroundBaseMediumBrush", c.TextSecondary);
        SetOrCreateBrush(sys, "SystemControlForegroundBaseMediumLowBrush", c.TextMuted);
        SetOrCreateBrush(sys, "SystemControlForegroundBaseLowBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "ControlStrongStrokeColorDefaultBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "ControlStrokeColorDefaultBrush", c.Border);

        SetOrCreateBrush(sys, "AccentFillColorDefaultBrush", c.Accent);
        SetOrCreateBrush(sys, "AccentFillColorSecondaryBrush", c.AccentHover);
        SetOrCreateBrush(sys, "AccentFillColorTertiaryBrush", c.AccentPressed);
        SetOrCreateBrush(sys, "AccentFillColorDisabledBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "SystemControlHighlightAccentBrush", c.Accent);
        SetOrCreateBrush(sys, "TextOnAccentFillColorPrimaryBrush", c.AccentText);
        SetOrCreateBrush(sys, "TextOnAccentFillColorSecondaryBrush", c.AccentText);
        SetOrCreateBrush(sys, "FocusStrokeColorOuterBrush", c.Accent);
        SetOrCreateBrush(sys, "FocusStrokeColorInnerBrush", c.Surface);

        // TextBox / PasswordBox 全状态
        SetOrCreateBrush(sys, "TextControlBackground", c.Surface);
        SetOrCreateBrush(sys, "TextControlBackgroundPointerOver", c.Surface);
        SetOrCreateBrush(sys, "TextControlBackgroundFocused", c.Surface);
        SetOrCreateBrush(sys, "TextControlBackgroundDisabled", c.SurfaceAlt);
        SetOrCreateBrush(sys, "TextControlForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "TextControlForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "TextControlForegroundFocused", c.TextPrimary);
        SetOrCreateBrush(sys, "TextControlForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "TextControlPlaceholderForeground", c.TextMuted);
        SetOrCreateBrush(sys, "TextControlPlaceholderForegroundPointerOver", c.TextMuted);
        SetOrCreateBrush(sys, "TextControlPlaceholderForegroundFocused", c.TextMuted);
        SetOrCreateBrush(sys, "TextControlPlaceholderForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "TextControlBorderBrush", c.Border);
        SetOrCreateBrush(sys, "TextControlBorderBrushPointerOver", c.BorderStrong);
        SetOrCreateBrush(sys, "TextControlBorderBrushFocused", c.Accent);
        SetOrCreateBrush(sys, "TextControlBorderBrushDisabled", c.Border);
        SetOrCreateBrush(sys, "TextControlButtonForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "TextControlButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "TextControlButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "TextControlButtonBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "TextControlButtonBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "TextControlSelectionHighlightColor", c.SelectionBg);
        SetOrCreateBrush(sys, "TextControlSelectionHighlightColorInInputBox", c.SelectionBg);
        SetOrCreateBrush(sys, "AccentFillColorSelectedTextBackgroundBrush", c.SelectionBg);

        // ComboBox & ComboBoxItem 全状态
        SetOrCreateBrush(sys, "ComboBoxBackground", c.Surface);
        SetOrCreateBrush(sys, "ComboBoxBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "ComboBoxBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "ComboBoxBackgroundDisabled", c.SurfaceAlt);
        SetOrCreateBrush(sys, "ComboBoxForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "ComboBoxPlaceHolderForeground", c.TextMuted);
        SetOrCreateBrush(sys, "ComboBoxPlaceHolderForegroundPointerOver", c.TextMuted);
        SetOrCreateBrush(sys, "ComboBoxPlaceHolderForegroundPressed", c.TextMuted);
        SetOrCreateBrush(sys, "ComboBoxDropDownGlyphForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "ComboBoxDropDownGlyphForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxDropDownGlyphForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxBorderBrush", c.Border);
        SetOrCreateBrush(sys, "ComboBoxBorderBrushPointerOver", c.BorderStrong);
        SetOrCreateBrush(sys, "ComboBoxBorderBrushPressed", c.BorderStrong);
        SetOrCreateBrush(sys, "ComboBoxDropDownBackground", c.Surface);
        SetOrCreateBrush(sys, "ComboBoxDropDownBorderBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "ComboBoxItemForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxItemForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxItemForegroundSelected", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxItemForegroundSelectedPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxItemForegroundSelectedPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxItemForegroundSelectedUnfocused", c.TextPrimary);
        SetOrCreateBrush(sys, "ComboBoxItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "ComboBoxItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "ComboBoxItemBackgroundSelected", c.AccentSoft);
        SetOrCreateBrush(sys, "ComboBoxItemBackgroundSelectedPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "ComboBoxItemBackgroundSelectedPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "ComboBoxItemBackgroundSelectedUnfocused", c.AccentSoft);
        SetOrCreateBrush(sys, "ComboBoxItemPillFillBrush", c.Accent);

        // CheckBox 全状态
        SetOrCreateBrush(sys, "CheckBoxForegroundUnchecked", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxForegroundUncheckedPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxForegroundUncheckedPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxForegroundUncheckedDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "CheckBoxForegroundChecked", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxForegroundCheckedPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxForegroundCheckedPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxForegroundCheckedDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "CheckBoxForegroundIndeterminate", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxForegroundIndeterminatePointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxForegroundIndeterminatePressed", c.TextPrimary);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundFillUnchecked", Colors.Transparent);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundFillUncheckedPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundFillUncheckedPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundStrokeUnchecked", c.BorderStrong);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundStrokeUncheckedPointerOver", c.TextSecondary);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundStrokeUncheckedPressed", c.Accent);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundFillChecked", c.Accent);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundFillCheckedPointerOver", c.AccentHover);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundFillCheckedPressed", c.AccentPressed);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundStrokeChecked", c.Accent);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundStrokeCheckedPointerOver", c.AccentHover);
        SetOrCreateBrush(sys, "CheckBoxCheckBackgroundStrokeCheckedPressed", c.AccentPressed);
        SetOrCreateBrush(sys, "CheckBoxCheckGlyphForegroundChecked", c.AccentText);
        SetOrCreateBrush(sys, "CheckBoxCheckGlyphForegroundCheckedPointerOver", c.AccentText);
        SetOrCreateBrush(sys, "CheckBoxCheckGlyphForegroundCheckedPressed", c.AccentText);

        // RadioButton 全状态
        SetOrCreateBrush(sys, "RadioButtonForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "RadioButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "RadioButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "RadioButtonForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseStroke", c.BorderStrong);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseStrokePointerOver", c.TextSecondary);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseStrokePressed", c.Accent);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseCheckedStroke", c.Accent);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseCheckedStrokePointerOver", c.AccentHover);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseCheckedStrokePressed", c.AccentPressed);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseCheckedFill", c.Accent);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseCheckedFillPointerOver", c.AccentHover);
        SetOrCreateBrush(sys, "RadioButtonOuterEllipseCheckedFillPressed", c.AccentPressed);
        SetOrCreateBrush(sys, "RadioButtonCheckGlyphFill", c.AccentText);
        SetOrCreateBrush(sys, "RadioButtonCheckGlyphFillPointerOver", c.AccentText);
        SetOrCreateBrush(sys, "RadioButtonCheckGlyphFillPressed", c.AccentText);

        // ContentDialog / Flyout / MenuFlyout / ToolTip 全状态
        SetOrCreateBrush(sys, "ContentDialogBackground", c.Surface);
        SetOrCreateBrush(sys, "ContentDialogForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "ContentDialogBorderBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "ContentDialogTopOverlay", c.Surface);

        SetOrCreateBrush(sys, "MenuFlyoutPresenterBackground", c.Surface);
        SetOrCreateBrush(sys, "MenuFlyoutPresenterBorderBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "MenuFlyoutItemForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "MenuFlyoutItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "MenuFlyoutItemForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "MenuFlyoutItemForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "MenuFlyoutItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "MenuFlyoutItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "MenuFlyoutItemKeyboardAcceleratorTextForeground", c.TextMuted);
        SetOrCreateBrush(sys, "MenuFlyoutSubItemForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "MenuFlyoutSubItemChevronForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "MenuFlyoutSeparatorBackground", c.Border);

        SetOrCreateBrush(sys, "FlyoutPresenterBackground", c.Surface);
        SetOrCreateBrush(sys, "FlyoutBorderThemeBrush", c.BorderStrong);

        // TextCommandBarFlyout / CommandBarFlyout / AppBarButton 全状态（避免运行时深浅切换后菜单白底白字）
        SetOrCreateBrush(sys, "CommandBarFlyoutBackground", c.Surface);
        SetOrCreateBrush(sys, "CommandBarFlyoutForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "CommandBarFlyoutBorderBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "CommandBarOverflowPresenterBackground", c.Surface);
        SetOrCreateBrush(sys, "CommandBarOverflowPresenterBorderBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonBackground", Colors.Transparent);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonBackgroundDisabled", Colors.Transparent);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonKeyboardTextLabelForeground", c.TextMuted);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonKeyboardTextLabelForegroundPointerOver", c.TextSecondary);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonKeyboardTextLabelForegroundPressed", c.TextSecondary);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonSubItemChevronForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonSubItemChevronPointerOverForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonSubItemChevronPressedForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "CommandBarFlyoutAppBarButtonSubItemChevronDisabledForeground", c.TextMuted);
        SetOrCreateBrush(sys, "AppBarButtonBackground", Colors.Transparent);
        SetOrCreateBrush(sys, "AppBarButtonBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "AppBarButtonBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "AppBarButtonBackgroundDisabled", Colors.Transparent);
        SetOrCreateBrush(sys, "AppBarButtonForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "AppBarButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "AppBarButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "AppBarButtonForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "AppBarButtonKeyboardAcceleratorTextForeground", c.TextMuted);
        SetOrCreateBrush(sys, "AppBarButtonKeyboardAcceleratorTextForegroundPointerOver", c.TextSecondary);
        SetOrCreateBrush(sys, "AppBarButtonKeyboardAcceleratorTextForegroundPressed", c.TextSecondary);
        SetOrCreateBrush(sys, "AppBarButtonKeyboardAcceleratorTextForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "AppBarButtonSubItemChevronForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "AppBarButtonSubItemChevronForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "AppBarButtonSubItemChevronForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "AppBarButtonSubItemChevronForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(sys, "AppBarSeparatorForeground", c.Border);

        SetOrCreateBrush(sys, "ToolTipBackground", c.Surface);
        SetOrCreateBrush(sys, "ToolTipBorderBrush", c.BorderStrong);
        SetOrCreateBrush(sys, "ToolTipForeground", c.TextPrimary);

        // Expander 全状态
        SetOrCreateBrush(sys, "ExpanderHeaderBackground", c.SurfaceAlt);
        SetOrCreateBrush(sys, "ExpanderHeaderBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "ExpanderHeaderBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "ExpanderHeaderForeground", c.TextPrimary);
        SetOrCreateBrush(sys, "ExpanderHeaderForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ExpanderHeaderForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(sys, "ExpanderContentBackground", c.Surface);
        SetOrCreateBrush(sys, "ExpanderHeaderBorderBrush", c.Border);
        SetOrCreateBrush(sys, "ExpanderContentBorderBrush", c.Border);
        SetOrCreateBrush(sys, "ExpanderChevronForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "ExpanderChevronForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ExpanderChevronForegroundPressed", c.TextPrimary);

        // ListViewItem / Hyperlink（与 NavigationViewItem / SelectorBarItem 选中底色及指示条保持一致）
        SetOrCreateBrush(sys, "ListViewItemForeground", c.TextSecondary);
        SetOrCreateBrush(sys, "ListViewItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ListViewItemForegroundSelected", c.TextPrimary);
        SetOrCreateBrush(sys, "ListViewItemForegroundSelectedPointerOver", c.TextPrimary);
        SetOrCreateBrush(sys, "ListViewItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "ListViewItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "ListViewItemBackgroundSelected", navActiveBg);
        SetOrCreateBrush(sys, "ListViewItemBackgroundSelectedPointerOver", c.SurfaceHover);
        SetOrCreateBrush(sys, "ListViewItemBackgroundSelectedPressed", c.SurfacePressed);
        SetOrCreateBrush(sys, "ListViewItemBackgroundSelectedDisabled", navActiveBg);
        SetOrCreateBrush(sys, "ListViewItemSelectionIndicatorBrush", c.Accent);
        SetOrCreateBrush(sys, "ListViewItemSelectionIndicatorPointerOverBrush", c.AccentHover);
        SetOrCreateBrush(sys, "ListViewItemSelectionIndicatorPressedBrush", c.AccentPressed);
        SetOrCreateBrush(sys, "ListViewItemSelectionIndicatorDisabledBrush", c.TextMuted);
        SetOrCreateBrush(sys, "ListViewItemCheckBoxSelectedBrush", c.Accent);
        SetOrCreateBrush(sys, "ListViewItemCheckBoxSelectedPointerOverBrush", c.AccentHover);
        SetOrCreateBrush(sys, "ListViewItemCheckBoxSelectedPressedBrush", c.AccentPressed);
        SetOrCreateBrush(sys, "HyperlinkForeground", c.Info);
        SetOrCreateBrush(sys, "HyperlinkForegroundPointerOver", c.Info);
        SetOrCreateBrush(sys, "HyperlinkForegroundPressed", c.Accent);
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        if (TryFindResource<SolidColorBrush>(resources, key, out var existing))
        {
            existing.Color = color;
        }
        else
        {
            resources[key] = new SolidColorBrush(color);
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

    private void SetOrCreateBrush(ResourceDictionary resources, string key, Color color)
    {
        if (_ownedSystemBrushes.TryGetValue(key, out var owned))
        {
            owned.Color = color;
            return;
        }

        // 绝不直接修改来自 WinUI 系统字典的冻结 SolidColorBrush（否则抛出 UnauthorizedAccessException）。
        var created = new SolidColorBrush(color);
        _ownedSystemBrushes[key] = created;
        resources[key] = created;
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

    public void ApplyNavigationChrome(Microsoft.UI.Xaml.Controls.NavigationView nav)
    {
        var isFluent = Palette == ThemePalette.Fluent;
        var contentGrid = FindNamedDescendant<Microsoft.UI.Xaml.Controls.Grid>(nav, "ContentGrid");
        if (contentGrid is not null)
        {
            contentGrid.BorderThickness = isFluent ? new Thickness(1, 1, 0, 0) : new Thickness(1, 0, 0, 0);
            contentGrid.CornerRadius = isFluent ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(0);
        }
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

    public PaletteColors PreviewPalette(ThemePalette palette, bool isDark)
        => ResolveCurrentPalette(palette, isDark);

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
        catch (Exception)
        {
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
        catch (Exception)
        {
            return false;
        }
    }
}
