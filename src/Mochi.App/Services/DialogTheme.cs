using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Mochi.App.Services;

public static class DialogTheme
{
    public static void Apply(ContentDialog dialog)
    {
        var appResources = Application.Current.Resources;
        foreach (var key in new[] { "TextControlBorderBrushFocused", "ComboBoxBackgroundBorderBrushFocused" })
        {
            if (appResources.TryGetValue(key, out var value))
            {
                dialog.Resources[key] = value;
            }
        }

        if (appResources.TryGetValue("BrandAccentButtonStyle", out var accentValue) && accentValue is Style accent &&
            appResources.TryGetValue("MochiSecondaryButtonStyle", out var secondaryValue) && secondaryValue is Style secondary)
        {
            dialog.PrimaryButtonStyle = secondary;
            dialog.SecondaryButtonStyle = secondary;
            dialog.CloseButtonStyle = secondary;
            switch (dialog.DefaultButton)
            {
                case ContentDialogButton.Secondary:
                    dialog.SecondaryButtonStyle = accent;
                    break;
                case ContentDialogButton.Close:
                    dialog.CloseButtonStyle = accent;
                    break;
                case ContentDialogButton.Primary:
                    dialog.PrimaryButtonStyle = accent;
                    break;
                case ContentDialogButton.None:
                    break;
            }
        }
    }
}
