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
    private readonly Dictionary<string, SolidColorBrush> _ownedSystemBrushes = new(StringComparer.Ordinal);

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

        CurrentColors = ResolveCurrentPalette(palette, IsDark);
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
        => TryFindResource<SolidColorBrush>(Application.Current.Resources, key, out var brush)
            ? brush
            : new SolidColorBrush(CurrentColors.TextPrimary);

    private void ApplyToWindow(Window window)
    {
        if (window.Content is FrameworkElement root)
        {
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

    private void MutateResources(PaletteColors c)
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
        // 与 SurfaceHover 同 RGB 但 Alpha=0，避免透明态到悬停态过渡时经过灰黑中间帧。
        SetBrush(resources, "MochiTransparentHoverBrush", Color.FromArgb(0, c.SurfaceHover.R, c.SurfaceHover.G, c.SurfaceHover.B));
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

        // 原生 NavigationView / SelectorBar 与列表项选中态画刷
        var isFluent = Palette == ThemePalette.Fluent;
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
        SetBrush(resources, "MochiNavActiveBorderBrush", isFluent ? Colors.Transparent : c.Border);
        SetBrush(resources, "MochiContentPaneBgBrush", contentPaneBg);
        SetBrush(resources, "MochiContentPaneBorderBrush", isFluent ? contentPaneBorder : Colors.Transparent);

        SetOrCreateBrush(resources, "NavigationViewExpandedPaneBackground", paneBg);
        SetOrCreateBrush(resources, "NavigationViewDefaultPaneBackground", paneBg);
        SetOrCreateBrush(resources, "NavigationViewTopPaneBackground", Colors.Transparent);
        SetOrCreateBrush(resources, "NavigationViewContentBackground", contentPaneBg);
        SetOrCreateBrush(resources, "NavigationViewContentGridBorderBrush", contentPaneBorder);
        SetOrCreateBrush(resources, "NavigationViewSelectionIndicatorForeground", c.Accent);
        SetOrCreateBrush(resources, "NavigationViewItemBackground", Colors.Transparent);
        SetOrCreateBrush(resources, "NavigationViewItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "NavigationViewItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "NavigationViewItemBackgroundDisabled", Colors.Transparent);
        SetOrCreateBrush(resources, "NavigationViewItemBackgroundSelected", navActiveBg);
        SetOrCreateBrush(resources, "NavigationViewItemBackgroundSelectedPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "NavigationViewItemBackgroundSelectedPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "NavigationViewItemBackgroundSelectedDisabled", navActiveBg);
        SetOrCreateBrush(resources, "NavigationViewItemForeground", c.TextSecondary);
        SetOrCreateBrush(resources, "NavigationViewItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "NavigationViewItemForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "NavigationViewItemForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "NavigationViewItemForegroundSelected", c.TextPrimary);
        SetOrCreateBrush(resources, "NavigationViewItemForegroundSelectedPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "NavigationViewItemForegroundSelectedPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "NavigationViewItemForegroundSelectedDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "NavigationViewItemHeaderForeground", c.TextMuted);
        SetOrCreateBrush(resources, "NavigationViewItemSeparatorForeground", c.Border);

        SetOrCreateBrush(resources, "SelectorBarItemPillFill", c.Accent);
        SetOrCreateBrush(resources, "SelectorBarItemDisabledPillFill", c.BorderStrong);
        SetOrCreateBrush(resources, "SelectorBarItemForeground", c.TextSecondary);
        SetOrCreateBrush(resources, "SelectorBarItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "SelectorBarItemForegroundSelected", c.TextPrimary);
        SetOrCreateBrush(resources, "SelectorBarItemForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "SelectorBarItemForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "SelectorBarItemBackground", Colors.Transparent);
        SetOrCreateBrush(resources, "SelectorBarItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "SelectorBarItemBackgroundSelected", Colors.Transparent);
        SetOrCreateBrush(resources, "SelectorBarItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "SelectorBarItemBackgroundDisabled", Colors.Transparent);

        // 通用文本与系统强调色（不污染未定制模板的 ButtonForeground / ButtonBackground）
        SetOrCreateBrush(resources, "TextFillColorPrimaryBrush", c.TextPrimary);
        SetOrCreateBrush(resources, "TextFillColorSecondaryBrush", c.TextSecondary);
        SetOrCreateBrush(resources, "TextFillColorTertiaryBrush", c.TextMuted);
        SetOrCreateBrush(resources, "TextFillColorDisabledBrush", c.TextMuted);
        SetOrCreateBrush(resources, "SystemControlForegroundBaseHighBrush", c.TextPrimary);
        SetOrCreateBrush(resources, "SystemControlForegroundBaseMediumBrush", c.TextSecondary);
        SetOrCreateBrush(resources, "SystemControlForegroundBaseMediumLowBrush", c.TextMuted);
        SetOrCreateBrush(resources, "SystemControlForegroundBaseLowBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "ControlStrongStrokeColorDefaultBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "ControlStrokeColorDefaultBrush", c.Border);

        SetOrCreateBrush(resources, "AccentFillColorDefaultBrush", c.Accent);
        SetOrCreateBrush(resources, "AccentFillColorSecondaryBrush", c.AccentHover);
        SetOrCreateBrush(resources, "AccentFillColorTertiaryBrush", c.AccentPressed);
        SetOrCreateBrush(resources, "TextOnAccentFillColorPrimaryBrush", c.AccentText);
        SetOrCreateBrush(resources, "TextOnAccentFillColorSecondaryBrush", c.AccentText);
        SetOrCreateBrush(resources, "FocusStrokeColorOuterBrush", c.Accent);
        SetOrCreateBrush(resources, "FocusStrokeColorInnerBrush", c.Surface);

        // TextBox / PasswordBox 全状态
        SetOrCreateBrush(resources, "TextControlBackground", c.Surface);
        SetOrCreateBrush(resources, "TextControlBackgroundPointerOver", c.Surface);
        SetOrCreateBrush(resources, "TextControlBackgroundFocused", c.Surface);
        SetOrCreateBrush(resources, "TextControlBackgroundDisabled", c.SurfaceAlt);
        SetOrCreateBrush(resources, "TextControlForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "TextControlForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "TextControlForegroundFocused", c.TextPrimary);
        SetOrCreateBrush(resources, "TextControlForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "TextControlPlaceholderForeground", c.TextMuted);
        SetOrCreateBrush(resources, "TextControlPlaceholderForegroundPointerOver", c.TextMuted);
        SetOrCreateBrush(resources, "TextControlPlaceholderForegroundFocused", c.TextMuted);
        SetOrCreateBrush(resources, "TextControlPlaceholderForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "TextControlBorderBrush", c.Border);
        SetOrCreateBrush(resources, "TextControlBorderBrushPointerOver", c.BorderStrong);
        SetOrCreateBrush(resources, "TextControlBorderBrushFocused", c.Accent);
        SetOrCreateBrush(resources, "TextControlBorderBrushDisabled", c.Border);
        SetOrCreateBrush(resources, "TextControlButtonForeground", c.TextSecondary);
        SetOrCreateBrush(resources, "TextControlButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "TextControlButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "TextControlButtonBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "TextControlButtonBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "TextControlSelectionHighlightColor", c.SelectionBg);
        SetOrCreateBrush(resources, "TextControlSelectionHighlightColorInInputBox", c.SelectionBg);
        SetOrCreateBrush(resources, "AccentFillColorSelectedTextBackgroundBrush", c.SelectionBg);

        // ComboBox & ComboBoxItem 全状态
        SetOrCreateBrush(resources, "ComboBoxBackground", c.Surface);
        SetOrCreateBrush(resources, "ComboBoxBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "ComboBoxBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "ComboBoxBackgroundDisabled", c.SurfaceAlt);
        SetOrCreateBrush(resources, "ComboBoxForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "ComboBoxPlaceHolderForeground", c.TextMuted);
        SetOrCreateBrush(resources, "ComboBoxPlaceHolderForegroundPointerOver", c.TextMuted);
        SetOrCreateBrush(resources, "ComboBoxPlaceHolderForegroundPressed", c.TextMuted);
        SetOrCreateBrush(resources, "ComboBoxDropDownGlyphForeground", c.TextSecondary);
        SetOrCreateBrush(resources, "ComboBoxDropDownGlyphForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxDropDownGlyphForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxBorderBrush", c.Border);
        SetOrCreateBrush(resources, "ComboBoxBorderBrushPointerOver", c.BorderStrong);
        SetOrCreateBrush(resources, "ComboBoxBorderBrushPressed", c.BorderStrong);
        SetOrCreateBrush(resources, "ComboBoxDropDownBackground", c.Surface);
        SetOrCreateBrush(resources, "ComboBoxDropDownBorderBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "ComboBoxItemForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxItemForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxItemForegroundSelected", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxItemForegroundSelectedPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxItemForegroundSelectedPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxItemForegroundSelectedUnfocused", c.TextPrimary);
        SetOrCreateBrush(resources, "ComboBoxItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "ComboBoxItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "ComboBoxItemBackgroundSelected", c.AccentSoft);
        SetOrCreateBrush(resources, "ComboBoxItemBackgroundSelectedPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "ComboBoxItemBackgroundSelectedPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "ComboBoxItemBackgroundSelectedUnfocused", c.AccentSoft);
        SetOrCreateBrush(resources, "ComboBoxItemPillFillBrush", c.Accent);

        // CheckBox 全状态
        SetOrCreateBrush(resources, "CheckBoxForegroundUnchecked", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxForegroundUncheckedPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxForegroundUncheckedPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxForegroundUncheckedDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "CheckBoxForegroundChecked", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxForegroundCheckedPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxForegroundCheckedPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxForegroundCheckedDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "CheckBoxForegroundIndeterminate", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxForegroundIndeterminatePointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxForegroundIndeterminatePressed", c.TextPrimary);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundFillUnchecked", Colors.Transparent);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundFillUncheckedPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundFillUncheckedPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundStrokeUnchecked", c.BorderStrong);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundStrokeUncheckedPointerOver", c.TextSecondary);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundStrokeUncheckedPressed", c.Accent);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundFillChecked", c.Accent);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundFillCheckedPointerOver", c.AccentHover);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundFillCheckedPressed", c.AccentPressed);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundStrokeChecked", c.Accent);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundStrokeCheckedPointerOver", c.AccentHover);
        SetOrCreateBrush(resources, "CheckBoxCheckBackgroundStrokeCheckedPressed", c.AccentPressed);
        SetOrCreateBrush(resources, "CheckBoxCheckGlyphForegroundChecked", c.AccentText);
        SetOrCreateBrush(resources, "CheckBoxCheckGlyphForegroundCheckedPointerOver", c.AccentText);
        SetOrCreateBrush(resources, "CheckBoxCheckGlyphForegroundCheckedPressed", c.AccentText);

        // RadioButton 全状态
        SetOrCreateBrush(resources, "RadioButtonForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "RadioButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "RadioButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "RadioButtonForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseStroke", c.BorderStrong);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseStrokePointerOver", c.TextSecondary);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseStrokePressed", c.Accent);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseCheckedStroke", c.Accent);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseCheckedStrokePointerOver", c.AccentHover);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseCheckedStrokePressed", c.AccentPressed);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseCheckedFill", c.Accent);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseCheckedFillPointerOver", c.AccentHover);
        SetOrCreateBrush(resources, "RadioButtonOuterEllipseCheckedFillPressed", c.AccentPressed);
        SetOrCreateBrush(resources, "RadioButtonCheckGlyphFill", c.AccentText);
        SetOrCreateBrush(resources, "RadioButtonCheckGlyphFillPointerOver", c.AccentText);
        SetOrCreateBrush(resources, "RadioButtonCheckGlyphFillPressed", c.AccentText);

        // ContentDialog / Flyout / MenuFlyout / ToolTip 全状态
        SetOrCreateBrush(resources, "ContentDialogBackground", c.Surface);
        SetOrCreateBrush(resources, "ContentDialogForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "ContentDialogBorderBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "ContentDialogTopOverlay", c.Surface);

        SetOrCreateBrush(resources, "MenuFlyoutPresenterBackground", c.Surface);
        SetOrCreateBrush(resources, "MenuFlyoutPresenterBorderBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "MenuFlyoutItemForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "MenuFlyoutItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "MenuFlyoutItemForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "MenuFlyoutItemForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "MenuFlyoutItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "MenuFlyoutItemBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "MenuFlyoutItemKeyboardAcceleratorTextForeground", c.TextMuted);
        SetOrCreateBrush(resources, "MenuFlyoutSubItemForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "MenuFlyoutSubItemChevronForeground", c.TextSecondary);
        SetOrCreateBrush(resources, "MenuFlyoutSeparatorBackground", c.Border);

        SetOrCreateBrush(resources, "FlyoutPresenterBackground", c.Surface);
        SetOrCreateBrush(resources, "FlyoutBorderThemeBrush", c.BorderStrong);

        // TextCommandBarFlyout / CommandBarFlyout / AppBarButton 全状态（避免运行时深浅切换后菜单白底白字）
        SetOrCreateBrush(resources, "CommandBarFlyoutBackground", c.Surface);
        SetOrCreateBrush(resources, "CommandBarFlyoutForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "CommandBarFlyoutBorderBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "CommandBarOverflowPresenterBackground", c.Surface);
        SetOrCreateBrush(resources, "CommandBarOverflowPresenterBorderBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonBackground", Colors.Transparent);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonBackgroundDisabled", Colors.Transparent);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonKeyboardTextLabelForeground", c.TextMuted);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonKeyboardTextLabelForegroundPointerOver", c.TextSecondary);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonKeyboardTextLabelForegroundPressed", c.TextSecondary);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonSubItemChevronForeground", c.TextSecondary);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonSubItemChevronPointerOverForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonSubItemChevronPressedForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "CommandBarFlyoutAppBarButtonSubItemChevronDisabledForeground", c.TextMuted);
        SetOrCreateBrush(resources, "AppBarButtonBackground", Colors.Transparent);
        SetOrCreateBrush(resources, "AppBarButtonBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "AppBarButtonBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "AppBarButtonBackgroundDisabled", Colors.Transparent);
        SetOrCreateBrush(resources, "AppBarButtonForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "AppBarButtonForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "AppBarButtonForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "AppBarButtonForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "AppBarButtonKeyboardAcceleratorTextForeground", c.TextMuted);
        SetOrCreateBrush(resources, "AppBarButtonKeyboardAcceleratorTextForegroundPointerOver", c.TextSecondary);
        SetOrCreateBrush(resources, "AppBarButtonKeyboardAcceleratorTextForegroundPressed", c.TextSecondary);
        SetOrCreateBrush(resources, "AppBarButtonKeyboardAcceleratorTextForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "AppBarButtonSubItemChevronForeground", c.TextSecondary);
        SetOrCreateBrush(resources, "AppBarButtonSubItemChevronForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "AppBarButtonSubItemChevronForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "AppBarButtonSubItemChevronForegroundDisabled", c.TextMuted);
        SetOrCreateBrush(resources, "AppBarSeparatorForeground", c.Border);

        SetOrCreateBrush(resources, "ToolTipBackground", c.Surface);
        SetOrCreateBrush(resources, "ToolTipBorderBrush", c.BorderStrong);
        SetOrCreateBrush(resources, "ToolTipForeground", c.TextPrimary);

        // Expander 全状态
        SetOrCreateBrush(resources, "ExpanderHeaderBackground", c.SurfaceAlt);
        SetOrCreateBrush(resources, "ExpanderHeaderBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "ExpanderHeaderBackgroundPressed", c.SurfacePressed);
        SetOrCreateBrush(resources, "ExpanderHeaderForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "ExpanderHeaderForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ExpanderHeaderForegroundPressed", c.TextPrimary);
        SetOrCreateBrush(resources, "ExpanderContentBackground", c.Surface);
        SetOrCreateBrush(resources, "ExpanderHeaderBorderBrush", c.Border);
        SetOrCreateBrush(resources, "ExpanderContentBorderBrush", c.Border);
        SetOrCreateBrush(resources, "ExpanderChevronForeground", c.TextSecondary);
        SetOrCreateBrush(resources, "ExpanderChevronForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ExpanderChevronForegroundPressed", c.TextPrimary);

        // ListViewItem / Hyperlink
        SetOrCreateBrush(resources, "ListViewItemForeground", c.TextPrimary);
        SetOrCreateBrush(resources, "ListViewItemForegroundPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ListViewItemForegroundSelected", c.TextPrimary);
        SetOrCreateBrush(resources, "ListViewItemForegroundSelectedPointerOver", c.TextPrimary);
        SetOrCreateBrush(resources, "ListViewItemBackgroundPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "ListViewItemBackgroundSelected", c.AccentSoft);
        SetOrCreateBrush(resources, "ListViewItemBackgroundSelectedPointerOver", c.SurfaceHover);
        SetOrCreateBrush(resources, "HyperlinkForeground", c.Info);
        SetOrCreateBrush(resources, "HyperlinkForegroundPointerOver", c.Info);
        SetOrCreateBrush(resources, "HyperlinkForegroundPressed", c.Accent);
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
