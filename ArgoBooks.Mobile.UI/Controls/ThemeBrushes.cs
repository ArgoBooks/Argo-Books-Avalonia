using Avalonia.Controls;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Controls;

/// <summary>Looks up a token brush for the control's current theme, for controls that draw themselves.</summary>
public static class ThemeBrushes
{
    public static IBrush Get(Control control, string key, IBrush? fallback = null) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : fallback ?? Brushes.Transparent;

    public static Color Color(Control control, string key, Color fallback) =>
        Get(control, key) is ISolidColorBrush solid ? solid.Color : fallback;
}
