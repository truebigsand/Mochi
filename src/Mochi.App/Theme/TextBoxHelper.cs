using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Mochi.App.Theme;

public static class TextBoxHelper
{
    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);
    private static readonly Thickness ZeroThickness = new(0);

    public static readonly DependencyProperty BorderlessProperty = DependencyProperty.RegisterAttached(
        "Borderless",
        typeof(bool),
        typeof(TextBoxHelper),
        new PropertyMetadata(false, OnBorderlessChanged));

    public static bool GetBorderless(DependencyObject obj) => (bool)obj.GetValue(BorderlessProperty);

    public static void SetBorderless(DependencyObject obj, bool value) => obj.SetValue(BorderlessProperty, value);

    private static void OnBorderlessChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || e.NewValue is not true)
        {
            return;
        }

        var res = box.Resources;
        res["TextControlBackground"] = TransparentBrush;
        res["TextControlBackgroundPointerOver"] = TransparentBrush;
        res["TextControlBackgroundFocused"] = TransparentBrush;
        res["TextControlBorderBrush"] = TransparentBrush;
        res["TextControlBorderBrushPointerOver"] = TransparentBrush;
        res["TextControlBorderBrushFocused"] = TransparentBrush;
        res["TextControlBorderThemeThicknessFocused"] = ZeroThickness;
    }
}
