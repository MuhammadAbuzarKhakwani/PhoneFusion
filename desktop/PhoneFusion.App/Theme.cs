using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace PhoneFusion.App;

/// <summary>
/// One set of colours for every PhoneFusion window, in light and dark. The dark values are the
/// palette's own dark steps, chosen for the dark surface, not an inverted light theme. The eight series
/// colours are used in this fixed order and never cycled.
/// </summary>
public static class Theme
{
    public static bool IsLight => (int)(Microsoft.Win32.Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) ?? 1) != 0;

    private static readonly (string Key, string Light, string Dark)[] Colours =
    [
        ("Page", "#F9F9F9", "#0B0B0B"), ("Surface", "#FFFFFF", "#191919"), ("Ink", "#191919", "#EFEFEF"),
        ("Ink2", "#666666", "#9C9C9C"), ("Grid", "#E7E7E7", "#303030"), ("Axis", "#C2C2C2", "#474747"),
        ("Border", "#1A0B0B0B", "#1AFFFFFF"), ("Track", "#CCE3FD", "#0E3D7E"),
        ("Series1", "#257DE0", "#338CED"), ("Series2", "#F47230", "#E76624"), ("Series3", "#00B894", "#00A888"),
        ("Series4", "#F2A600", "#D28E05"), ("Series5", "#EE7FAC", "#E24D8B"), ("Series6", "#008A17", "#0AAC23"),
        ("Series7", "#6A4CE2", "#9887EF"), ("Series8", "#EC4647", "#EB6263"),
        ("Good", "#0AAC23", "#0AAC23"), ("Critical", "#DC3C3D", "#DC3C3D"),
    ];

    public static void Apply(FrameworkElement root)
    {
        var light = IsLight;
        foreach (var (key, lightHex, darkHex) in Colours)
            root.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(light ? lightHex : darkHex));
    }

    /// <summary>The colour for the n-th series (0-based). Past eight, everything shares the neutral ink.</summary>
    public static System.Windows.Media.Brush Series(FrameworkElement root, int index) =>
        (System.Windows.Media.Brush)root.FindResource(index is >= 0 and < 8 ? $"Series{index + 1}" : "Ink2");

    /// <summary>Text drawn on top of a series colour: white, except dark on the yellow slot.</summary>
    public static System.Windows.Media.Brush InkOn(int seriesIndex) =>
        seriesIndex == 3 && IsLight ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White;
}
