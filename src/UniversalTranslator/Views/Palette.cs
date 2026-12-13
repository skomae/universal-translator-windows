using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using UniversalTranslator.Core;

namespace UniversalTranslator.Views;

/// <summary>
/// The app's colours as dynamic resources (<c>Ut*</c>), swapped as a set when
/// the theme changes: System follows Windows' light/dark setting, and Pure black
/// is true #000000 for OLED screens, with cards on near-black so they stay
/// readable, the same as Android.
/// </summary>
public static class Palette
{
    private static readonly Dictionary<string, string> Dark = new()
    {
        ["UtBg"] = "#12141A", ["UtCard"] = "#1B1F27", ["UtCardSelected"] = "#24324D", ["UtBorder"] = "#2B3140",
        ["UtText"] = "#F2F4F8", ["UtSub"] = "#A9B4C2", ["UtPinyin"] = "#9DB0C8", ["UtTranslation"] = "#7FB3FF",
        ["UtMeta"] = "#6B7482", ["UtAccent"] = "#2D6CDF", ["UtOnAccent"] = "#FFFFFF", ["UtLive"] = "#E5484D",
        ["UtScrim"] = "#B3000000", ["UtSelection"] = "#663D8BFF",
    };

    private static readonly Dictionary<string, string> Black = new(Dark)
    {
        ["UtBg"] = "#000000", ["UtCard"] = "#0B0B0D", ["UtCardSelected"] = "#16223A", ["UtBorder"] = "#1C1F26",
    };

    private static readonly Dictionary<string, string> Light = new()
    {
        ["UtBg"] = "#F6F7F9", ["UtCard"] = "#FFFFFF", ["UtCardSelected"] = "#DCE8FF", ["UtBorder"] = "#D9DEE6",
        ["UtText"] = "#11151C", ["UtSub"] = "#4A5563", ["UtPinyin"] = "#5A6B82", ["UtTranslation"] = "#1F5FD1",
        ["UtMeta"] = "#6B7482", ["UtAccent"] = "#2D6CDF", ["UtOnAccent"] = "#FFFFFF", ["UtLive"] = "#D93036",
        ["UtScrim"] = "#80000000", ["UtSelection"] = "#553D8BFF",
    };

    public static void Apply(AppTheme theme)
    {
        var app = Application.Current;
        if (app is null) return;

        var dark = theme switch
        {
            AppTheme.Light => false,
            AppTheme.Dark or AppTheme.Black => true,
            _ => app.PlatformSettings?.GetColorValues().ThemeVariant != Avalonia.Platform.PlatformThemeVariant.Light,
        };
        app.RequestedThemeVariant = theme switch
        {
            AppTheme.System => ThemeVariant.Default,
            AppTheme.Light => ThemeVariant.Light,
            _ => ThemeVariant.Dark,
        };

        var colours = theme == AppTheme.Black ? Black : dark ? Dark : Light;
        foreach (var (key, hex) in colours)
        {
            app.Resources[key] = new SolidColorBrush(Color.Parse(hex));
        }
    }

    /// <summary>Text sizes as resources, so every line in every layout follows Ctrl+= / Ctrl+-.</summary>
    public static void SetTextSize(double size)
    {
        var app = Application.Current;
        if (app is null) return;
        app.Resources["UtTextSize"] = size;
        app.Resources["UtMidTextSize"] = Math.Max(13, Math.Round(size * 0.8));
        app.Resources["UtSmallTextSize"] = Math.Max(12, Math.Round(size * 0.6));
    }

    /// <summary>Re-applies System when Windows switches between light and dark.</summary>
    public static void FollowSystem(Func<AppTheme> current)
    {
        var settings = Application.Current?.PlatformSettings;
        if (settings is null) return;
        settings.ColorValuesChanged += (_, _) =>
        {
            if (current() == AppTheme.System) Apply(AppTheme.System);
        };
    }
}
