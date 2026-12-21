using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Mochi.App.Theme;

internal sealed class SystemBrushOverrides
{
    private readonly Dictionary<string, SolidColorBrush> _ownedBrushes = new(StringComparer.Ordinal);

    public ResourceDictionary Dictionary { get; } = new();

    public void Apply(PaletteColors c)
    {
        var transparentHover = Color.FromArgb(0, c.SurfaceHover.R, c.SurfaceHover.G, c.SurfaceHover.B);

        // 原生按钮全状态画刷（AccentButton / DefaultButton / SubtleButton），避免悬停往返后文字滞留。
        Set("AccentButtonBackground", c.Accent);
        Set("AccentButtonBackgroundPointerOver", c.AccentHover);
        Set("AccentButtonBackgroundPressed", c.AccentPressed);
        Set("AccentButtonBackgroundDisabled", c.SurfaceAlt);
        Set("AccentButtonBorderBrush", c.Accent);
        Set("AccentButtonBorderBrushPointerOver", c.AccentHover);
        Set("AccentButtonBorderBrushPressed", c.AccentPressed);
        Set("AccentButtonBorderBrushDisabled", c.Border);
        Set("AccentButtonForeground", c.AccentText);
        Set("AccentButtonForegroundPointerOver", c.AccentText);
        Set("AccentButtonForegroundPressed", c.AccentText);
        Set("AccentButtonForegroundDisabled", c.TextMuted);

        Set("ButtonBackground", c.Surface);
        Set("ButtonBackgroundPointerOver", c.SurfaceHover);
        Set("ButtonBackgroundPressed", c.SurfacePressed);
        Set("ButtonBackgroundDisabled", c.SurfaceAlt);
        Set("ButtonBorderBrush", c.Border);
        Set("ButtonBorderBrushPointerOver", c.BorderStrong);
        Set("ButtonBorderBrushPressed", c.BorderStrong);
        Set("ButtonBorderBrushDisabled", c.Border);
        Set("ButtonForeground", c.TextPrimary);
        Set("ButtonForegroundPointerOver", c.TextPrimary);
        Set("ButtonForegroundPressed", c.TextPrimary);
        Set("ButtonForegroundDisabled", c.TextMuted);

        Set("SubtleButtonBackground", transparentHover);
        Set("SubtleButtonBackgroundPointerOver", c.SurfaceHover);
        Set("SubtleButtonBackgroundPressed", c.SurfacePressed);
        Set("SubtleButtonBackgroundDisabled", Colors.Transparent);
        Set("SubtleButtonBorderBrush", Colors.Transparent);
        Set("SubtleButtonBorderBrushPointerOver", Colors.Transparent);
        Set("SubtleButtonBorderBrushPressed", Colors.Transparent);
        Set("SubtleButtonBorderBrushDisabled", Colors.Transparent);
        Set("SubtleButtonForeground", c.TextSecondary);
        Set("SubtleButtonForegroundPointerOver", c.TextPrimary);
        Set("SubtleButtonForegroundPressed", c.TextPrimary);
        Set("SubtleButtonForegroundDisabled", c.TextMuted);

        Set("CardBackgroundFillColorDefaultBrush", c.Surface);
        Set("CardStrokeColorDefaultBrush", c.Border);
        Set("DividerStrokeColorDefaultBrush", c.Border);
        Set("SystemFillColorCriticalBrush", c.Danger);

        Set("NavigationViewExpandedPaneBackground", c.SidebarBgMica);
        Set("NavigationViewDefaultPaneBackground", c.SidebarBgMica);
        Set("NavigationViewTopPaneBackground", Colors.Transparent);
        Set("NavigationViewContentBackground", Colors.Transparent);
        Set("NavigationViewContentGridBorderBrush", Colors.Transparent);
        Set("NavigationViewSelectionIndicatorForeground", c.Accent);
        Set("NavigationViewItemBackground", Colors.Transparent);
        Set("NavigationViewItemBackgroundPointerOver", c.SurfaceHover);
        Set("NavigationViewItemBackgroundPressed", c.SurfacePressed);
        Set("NavigationViewItemBackgroundDisabled", Colors.Transparent);
        Set("NavigationViewItemBackgroundSelected", c.SurfaceHover);
        Set("NavigationViewItemBackgroundSelectedPointerOver", c.SurfaceHover);
        Set("NavigationViewItemBackgroundSelectedPressed", c.SurfacePressed);
        Set("NavigationViewItemBackgroundSelectedDisabled", c.SurfaceHover);
        Set("NavigationViewItemForeground", c.TextSecondary);
        Set("NavigationViewItemForegroundPointerOver", c.TextPrimary);
        Set("NavigationViewItemForegroundPressed", c.TextPrimary);
        Set("NavigationViewItemForegroundDisabled", c.TextMuted);
        Set("NavigationViewItemForegroundSelected", c.TextPrimary);
        Set("NavigationViewItemForegroundSelectedPointerOver", c.TextPrimary);
        Set("NavigationViewItemForegroundSelectedPressed", c.TextPrimary);
        Set("NavigationViewItemForegroundSelectedDisabled", c.TextMuted);
        Set("NavigationViewItemHeaderForeground", c.TextMuted);
        Set("NavigationViewItemSeparatorForeground", c.Border);

        Set("SelectorBarItemPillFill", c.Accent);
        Set("SelectorBarItemDisabledPillFill", c.BorderStrong);
        Set("SelectorBarItemForeground", c.TextSecondary);
        Set("SelectorBarItemForegroundPointerOver", c.TextPrimary);
        Set("SelectorBarItemForegroundSelected", c.TextPrimary);
        Set("SelectorBarItemForegroundPressed", c.TextPrimary);
        Set("SelectorBarItemForegroundDisabled", c.TextMuted);
        Set("SelectorBarItemBackground", Colors.Transparent);
        Set("SelectorBarItemBackgroundPointerOver", c.SurfaceHover);
        Set("SelectorBarItemBackgroundSelected", Colors.Transparent);
        Set("SelectorBarItemBackgroundPressed", c.SurfacePressed);
        Set("SelectorBarItemBackgroundDisabled", Colors.Transparent);

        Set("TextFillColorPrimaryBrush", c.TextPrimary);
        Set("TextFillColorSecondaryBrush", c.TextSecondary);
        Set("TextFillColorTertiaryBrush", c.TextMuted);
        Set("TextFillColorDisabledBrush", c.TextMuted);
        Set("SystemControlForegroundBaseHighBrush", c.TextPrimary);
        Set("SystemControlForegroundBaseMediumBrush", c.TextSecondary);
        Set("SystemControlForegroundBaseMediumLowBrush", c.TextMuted);
        Set("SystemControlForegroundBaseLowBrush", c.BorderStrong);
        Set("ControlStrongStrokeColorDefaultBrush", c.BorderStrong);
        Set("ControlStrokeColorDefaultBrush", c.Border);

        Set("AccentFillColorDefaultBrush", c.Accent);
        Set("AccentFillColorSecondaryBrush", c.AccentHover);
        Set("AccentFillColorTertiaryBrush", c.AccentPressed);
        Set("AccentFillColorDisabledBrush", c.BorderStrong);
        Set("SystemControlHighlightAccentBrush", c.Accent);
        Set("TextOnAccentFillColorPrimaryBrush", c.AccentText);
        Set("TextOnAccentFillColorSecondaryBrush", c.AccentText);
        Set("FocusStrokeColorOuterBrush", c.Accent);
        Set("FocusStrokeColorInnerBrush", c.Surface);

        Set("TextControlBackground", c.Surface);
        Set("TextControlBackgroundPointerOver", c.Surface);
        Set("TextControlBackgroundFocused", c.Surface);
        Set("TextControlBackgroundDisabled", c.SurfaceAlt);
        Set("TextControlForeground", c.TextPrimary);
        Set("TextControlForegroundPointerOver", c.TextPrimary);
        Set("TextControlForegroundFocused", c.TextPrimary);
        Set("TextControlForegroundDisabled", c.TextMuted);
        Set("TextControlPlaceholderForeground", c.TextMuted);
        Set("TextControlPlaceholderForegroundPointerOver", c.TextMuted);
        Set("TextControlPlaceholderForegroundFocused", c.TextMuted);
        Set("TextControlPlaceholderForegroundDisabled", c.TextMuted);
        Set("TextControlBorderBrush", c.Border);
        Set("TextControlBorderBrushPointerOver", c.BorderStrong);
        Set("TextControlBorderBrushFocused", c.Accent);
        Set("TextControlBorderBrushDisabled", c.Border);
        Set("TextControlButtonForeground", c.TextSecondary);
        Set("TextControlButtonForegroundPointerOver", c.TextPrimary);
        Set("TextControlButtonForegroundPressed", c.TextPrimary);
        Set("TextControlButtonBackgroundPointerOver", c.SurfaceHover);
        Set("TextControlButtonBackgroundPressed", c.SurfacePressed);
        Set("TextControlSelectionHighlightColor", c.SelectionBg);
        Set("TextControlSelectionHighlightColorInInputBox", c.SelectionBg);
        Set("AccentFillColorSelectedTextBackgroundBrush", c.SelectionBg);

        Set("ComboBoxBackground", c.Surface);
        Set("ComboBoxBackgroundPointerOver", c.SurfaceHover);
        Set("ComboBoxBackgroundPressed", c.SurfacePressed);
        Set("ComboBoxBackgroundDisabled", c.SurfaceAlt);
        Set("ComboBoxForeground", c.TextPrimary);
        Set("ComboBoxForegroundPointerOver", c.TextPrimary);
        Set("ComboBoxForegroundPressed", c.TextPrimary);
        Set("ComboBoxForegroundDisabled", c.TextMuted);
        Set("ComboBoxPlaceHolderForeground", c.TextMuted);
        Set("ComboBoxPlaceHolderForegroundPointerOver", c.TextMuted);
        Set("ComboBoxPlaceHolderForegroundPressed", c.TextMuted);
        Set("ComboBoxDropDownGlyphForeground", c.TextSecondary);
        Set("ComboBoxDropDownGlyphForegroundPointerOver", c.TextPrimary);
        Set("ComboBoxDropDownGlyphForegroundPressed", c.TextPrimary);
        Set("ComboBoxDropDownGlyphForegroundDisabled", c.TextMuted);
        Set("ComboBoxPlaceHolderForegroundDisabled", c.TextMuted);
        Set("ComboBoxBorderBrush", c.Border);
        Set("ComboBoxBorderBrushPointerOver", c.BorderStrong);
        Set("ComboBoxBorderBrushPressed", c.BorderStrong);
        Set("ComboBoxBorderBrushDisabled", c.Border);
        Set("ComboBoxDropDownBackground", c.Surface);
        Set("ComboBoxDropDownBorderBrush", c.BorderStrong);
        Set("ComboBoxItemForeground", c.TextPrimary);
        Set("ComboBoxItemForegroundPointerOver", c.TextPrimary);
        Set("ComboBoxItemForegroundPressed", c.TextPrimary);
        Set("ComboBoxItemForegroundSelected", c.TextPrimary);
        Set("ComboBoxItemForegroundSelectedPointerOver", c.TextPrimary);
        Set("ComboBoxItemForegroundSelectedPressed", c.TextPrimary);
        Set("ComboBoxItemForegroundSelectedUnfocused", c.TextPrimary);
        Set("ComboBoxItemBackgroundPointerOver", c.SurfaceHover);
        Set("ComboBoxItemBackgroundPressed", c.SurfacePressed);
        Set("ComboBoxItemBackgroundSelected", c.AccentSoft);
        Set("ComboBoxItemBackgroundSelectedPointerOver", c.SurfaceHover);
        Set("ComboBoxItemBackgroundSelectedPressed", c.SurfacePressed);
        Set("ComboBoxItemBackgroundSelectedUnfocused", c.AccentSoft);
        Set("ComboBoxItemPillFillBrush", c.Accent);

        Set("CheckBoxForegroundUnchecked", c.TextPrimary);
        Set("CheckBoxForegroundUncheckedPointerOver", c.TextPrimary);
        Set("CheckBoxForegroundUncheckedPressed", c.TextPrimary);
        Set("CheckBoxForegroundUncheckedDisabled", c.TextMuted);
        Set("CheckBoxForegroundChecked", c.TextPrimary);
        Set("CheckBoxForegroundCheckedPointerOver", c.TextPrimary);
        Set("CheckBoxForegroundCheckedPressed", c.TextPrimary);
        Set("CheckBoxForegroundCheckedDisabled", c.TextMuted);
        Set("CheckBoxForegroundIndeterminate", c.TextPrimary);
        Set("CheckBoxForegroundIndeterminatePointerOver", c.TextPrimary);
        Set("CheckBoxForegroundIndeterminatePressed", c.TextPrimary);
        Set("CheckBoxCheckBackgroundFillUnchecked", Colors.Transparent);
        Set("CheckBoxCheckBackgroundFillUncheckedPointerOver", c.SurfaceHover);
        Set("CheckBoxCheckBackgroundFillUncheckedPressed", c.SurfacePressed);
        Set("CheckBoxCheckBackgroundFillUncheckedDisabled", c.SurfaceAlt);
        Set("CheckBoxCheckBackgroundStrokeUnchecked", c.BorderStrong);
        Set("CheckBoxCheckBackgroundStrokeUncheckedPointerOver", c.TextSecondary);
        Set("CheckBoxCheckBackgroundStrokeUncheckedPressed", c.Accent);
        Set("CheckBoxCheckBackgroundStrokeUncheckedDisabled", c.Border);
        Set("CheckBoxCheckBackgroundFillChecked", c.Accent);
        Set("CheckBoxCheckBackgroundFillCheckedPointerOver", c.AccentHover);
        Set("CheckBoxCheckBackgroundFillCheckedPressed", c.AccentPressed);
        Set("CheckBoxCheckBackgroundFillCheckedDisabled", c.BorderStrong);
        Set("CheckBoxCheckBackgroundStrokeChecked", c.Accent);
        Set("CheckBoxCheckBackgroundStrokeCheckedPointerOver", c.AccentHover);
        Set("CheckBoxCheckBackgroundStrokeCheckedPressed", c.AccentPressed);
        Set("CheckBoxCheckBackgroundStrokeCheckedDisabled", c.BorderStrong);
        Set("CheckBoxCheckGlyphForegroundChecked", c.AccentText);
        Set("CheckBoxCheckGlyphForegroundCheckedPointerOver", c.AccentText);
        Set("CheckBoxCheckGlyphForegroundCheckedPressed", c.AccentText);
        Set("CheckBoxCheckGlyphForegroundCheckedDisabled", c.TextMuted);

        Set("RadioButtonForeground", c.TextPrimary);
        Set("RadioButtonForegroundPointerOver", c.TextPrimary);
        Set("RadioButtonForegroundPressed", c.TextPrimary);
        Set("RadioButtonForegroundDisabled", c.TextMuted);
        Set("RadioButtonOuterEllipseStroke", c.BorderStrong);
        Set("RadioButtonOuterEllipseStrokePointerOver", c.TextSecondary);
        Set("RadioButtonOuterEllipseStrokePressed", c.Accent);
        Set("RadioButtonOuterEllipseStrokeDisabled", c.Border);
        Set("RadioButtonOuterEllipseCheckedStroke", c.Accent);
        Set("RadioButtonOuterEllipseCheckedStrokePointerOver", c.AccentHover);
        Set("RadioButtonOuterEllipseCheckedStrokePressed", c.AccentPressed);
        Set("RadioButtonOuterEllipseCheckedStrokeDisabled", c.BorderStrong);
        Set("RadioButtonOuterEllipseCheckedFill", c.Accent);
        Set("RadioButtonOuterEllipseCheckedFillPointerOver", c.AccentHover);
        Set("RadioButtonOuterEllipseCheckedFillPressed", c.AccentPressed);
        Set("RadioButtonOuterEllipseCheckedFillDisabled", c.BorderStrong);
        Set("RadioButtonCheckGlyphFill", c.AccentText);
        Set("RadioButtonCheckGlyphFillPointerOver", c.AccentText);
        Set("RadioButtonCheckGlyphFillPressed", c.AccentText);
        Set("RadioButtonCheckGlyphFillDisabled", c.TextMuted);

        Set("ContentDialogBackground", c.Surface);
        Set("ContentDialogForeground", c.TextPrimary);
        Set("ContentDialogBorderBrush", c.BorderStrong);
        Set("ContentDialogTopOverlay", c.Surface);
        Set("ContentDialogSeparatorFill", c.Border);

        Set("MenuFlyoutPresenterBackground", c.Surface);
        Set("MenuFlyoutPresenterBorderBrush", c.BorderStrong);
        Set("MenuFlyoutItemForeground", c.TextPrimary);
        Set("MenuFlyoutItemForegroundPointerOver", c.TextPrimary);
        Set("MenuFlyoutItemForegroundPressed", c.TextPrimary);
        Set("MenuFlyoutItemForegroundDisabled", c.TextMuted);
        Set("MenuFlyoutItemBackgroundPointerOver", c.SurfaceHover);
        Set("MenuFlyoutItemBackgroundPressed", c.SurfacePressed);
        Set("MenuFlyoutItemBackgroundDisabled", Colors.Transparent);
        Set("MenuFlyoutItemKeyboardAcceleratorTextForeground", c.TextMuted);
        Set("MenuFlyoutSubItemForeground", c.TextPrimary);
        Set("MenuFlyoutSubItemChevronForeground", c.TextSecondary);
        Set("MenuFlyoutSeparatorBackground", c.Border);

        Set("FlyoutPresenterBackground", c.Surface);
        Set("FlyoutBorderThemeBrush", c.BorderStrong);

        Set("CommandBarFlyoutBackground", c.Surface);
        Set("CommandBarFlyoutForeground", c.TextPrimary);
        Set("CommandBarFlyoutBorderBrush", c.BorderStrong);
        Set("CommandBarOverflowPresenterBackground", c.Surface);
        Set("CommandBarOverflowPresenterBorderBrush", c.BorderStrong);
        Set("CommandBarFlyoutAppBarButtonBackground", Colors.Transparent);
        Set("CommandBarFlyoutAppBarButtonBackgroundPointerOver", c.SurfaceHover);
        Set("CommandBarFlyoutAppBarButtonBackgroundPressed", c.SurfacePressed);
        Set("CommandBarFlyoutAppBarButtonBackgroundDisabled", Colors.Transparent);
        Set("CommandBarFlyoutAppBarButtonForeground", c.TextPrimary);
        Set("CommandBarFlyoutAppBarButtonForegroundPointerOver", c.TextPrimary);
        Set("CommandBarFlyoutAppBarButtonForegroundPressed", c.TextPrimary);
        Set("CommandBarFlyoutAppBarButtonForegroundDisabled", c.TextMuted);
        Set("CommandBarFlyoutAppBarButtonKeyboardTextLabelForeground", c.TextMuted);
        Set("CommandBarFlyoutAppBarButtonKeyboardTextLabelForegroundPointerOver", c.TextSecondary);
        Set("CommandBarFlyoutAppBarButtonKeyboardTextLabelForegroundPressed", c.TextSecondary);
        Set("CommandBarFlyoutAppBarButtonSubItemChevronForeground", c.TextSecondary);
        Set("CommandBarFlyoutAppBarButtonSubItemChevronPointerOverForeground", c.TextPrimary);
        Set("CommandBarFlyoutAppBarButtonSubItemChevronPressedForeground", c.TextPrimary);
        Set("CommandBarFlyoutAppBarButtonSubItemChevronDisabledForeground", c.TextMuted);
        Set("AppBarButtonBackground", Colors.Transparent);
        Set("AppBarButtonBackgroundPointerOver", c.SurfaceHover);
        Set("AppBarButtonBackgroundPressed", c.SurfacePressed);
        Set("AppBarButtonBackgroundDisabled", Colors.Transparent);
        Set("AppBarButtonForeground", c.TextPrimary);
        Set("AppBarButtonForegroundPointerOver", c.TextPrimary);
        Set("AppBarButtonForegroundPressed", c.TextPrimary);
        Set("AppBarButtonForegroundDisabled", c.TextMuted);
        Set("AppBarButtonKeyboardAcceleratorTextForeground", c.TextMuted);
        Set("AppBarButtonKeyboardAcceleratorTextForegroundPointerOver", c.TextSecondary);
        Set("AppBarButtonKeyboardAcceleratorTextForegroundPressed", c.TextSecondary);
        Set("AppBarButtonKeyboardAcceleratorTextForegroundDisabled", c.TextMuted);
        Set("AppBarButtonSubItemChevronForeground", c.TextSecondary);
        Set("AppBarButtonSubItemChevronForegroundPointerOver", c.TextPrimary);
        Set("AppBarButtonSubItemChevronForegroundPressed", c.TextPrimary);
        Set("AppBarButtonSubItemChevronForegroundDisabled", c.TextMuted);
        Set("AppBarSeparatorForeground", c.Border);

        Set("ToolTipBackground", c.Surface);
        Set("ToolTipBorderBrush", c.BorderStrong);
        Set("ToolTipForeground", c.TextPrimary);

        Set("ExpanderHeaderBackground", c.SurfaceAlt);
        Set("ExpanderHeaderBackgroundPointerOver", c.SurfaceHover);
        Set("ExpanderHeaderBackgroundPressed", c.SurfacePressed);
        Set("ExpanderHeaderForeground", c.TextPrimary);
        Set("ExpanderHeaderForegroundPointerOver", c.TextPrimary);
        Set("ExpanderHeaderForegroundPressed", c.TextPrimary);
        Set("ExpanderContentBackground", c.Surface);
        Set("ExpanderHeaderBorderBrush", c.Border);
        Set("ExpanderContentBorderBrush", c.Border);
        Set("ExpanderChevronForeground", c.TextSecondary);
        Set("ExpanderChevronForegroundPointerOver", c.TextPrimary);
        Set("ExpanderChevronForegroundPressed", c.TextPrimary);

        Set("ListViewItemForeground", c.TextSecondary);
        Set("ListViewItemForegroundPointerOver", c.TextPrimary);
        Set("ListViewItemForegroundSelected", c.TextPrimary);
        Set("ListViewItemForegroundSelectedPointerOver", c.TextPrimary);
        Set("ListViewItemBackgroundPointerOver", c.SurfaceHover);
        Set("ListViewItemBackgroundPressed", c.SurfacePressed);
        Set("ListViewItemBackgroundSelected", c.SurfaceHover);
        Set("ListViewItemBackgroundSelectedPointerOver", c.SurfaceHover);
        Set("ListViewItemBackgroundSelectedPressed", c.SurfacePressed);
        Set("ListViewItemBackgroundSelectedDisabled", c.SurfaceHover);
        Set("ListViewItemSelectionIndicatorBrush", c.Accent);
        Set("ListViewItemSelectionIndicatorPointerOverBrush", c.AccentHover);
        Set("ListViewItemSelectionIndicatorPressedBrush", c.AccentPressed);
        Set("ListViewItemSelectionIndicatorDisabledBrush", c.TextMuted);
        Set("ListViewItemCheckBoxSelectedBrush", c.Accent);
        Set("ListViewItemCheckBoxSelectedPointerOverBrush", c.AccentHover);
        Set("ListViewItemCheckBoxSelectedPressedBrush", c.AccentPressed);
        Set("HyperlinkForeground", c.Info);
        Set("HyperlinkForegroundPointerOver", c.Info);
        Set("HyperlinkForegroundPressed", c.Accent);
    }

    private void Set(string key, Color color)
    {
        if (_ownedBrushes.TryGetValue(key, out var owned))
        {
            owned.Color = color;
            return;
        }

        // 绝不直接修改来自 WinUI 系统字典的冻结 SolidColorBrush（否则抛出 UnauthorizedAccessException）。
        var created = new SolidColorBrush(color);
        _ownedBrushes[key] = created;
        Dictionary[key] = created;
    }
}
