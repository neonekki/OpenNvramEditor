using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace NvramEditor;

public enum ThemeKind { Light, Dark, Oled }

/// <summary>Follows the Windows theme. The brushes sit in one dictionary that is swapped when Windows changes.</summary>
public static class Theme
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AccentKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    private static readonly (string Key, string Light, string Dark, string Oled)[] Palette =
    [
        ("BgWindow", "#F3F3F3", "#202020", "#000000"),
        ("BgLayer", "#F9F9F9", "#272727", "#00000000"),
        ("BgCard", "#FFFFFF", "#2D2D2D", "#0B0B0B"),
        ("BgCardHover", "#F6F6F6", "#323232", "#151515"),
        ("BgControl", "#FBFBFB", "#353535", "#141414"),
        ("BgControlHover", "#F0F0F0", "#3C3C3C", "#1E1E1E"),
        ("BgNavHover", "#0A000000", "#0FFFFFFF", "#0FFFFFFF"),
        ("BgSelected", "#12000000", "#17FFFFFF", "#17FFFFFF"),
        ("LineSubtle", "#E5E5E5", "#3A3A3A", "#1F1F1F"),
        ("LineControl", "#D0D0D0", "#454545", "#2C2C2C"),
        ("TextPrimary", "#1A1A1A", "#FFFFFF", "#FFFFFF"),
        ("TextSecondary", "#5C5C5C", "#C8C8C8", "#BEBEBE"),
        ("TextMuted", "#6E6E6E", "#9E9E9E", "#8C8C8C"),
        ("Accent", "#000000", "#FFFFFF", "#FFFFFF"),
        ("AccentHover", "#2B2B2B", "#E6E6E6", "#E6E6E6"),
        ("AccentPressed", "#444444", "#CCCCCC", "#CCCCCC"),
        ("TextOnAccent", "#FFFFFF", "#000000", "#000000"),
        ("Changed", "#8A6100", "#F2C661", "#F2C661"),
        ("Danger", "#C42B1C", "#FF8A80", "#FF8A80"),
    ];

    private static ResourceDictionary? _brushes;

    public static ThemeKind Current { get; private set; }

    /// <summary>Reads the Windows theme and repaints every open window if it changed.</summary>
    public static void Refresh()
    {
        var theme = Resolve(
            Environment.GetEnvironmentVariable("NEONEKKI_THEME"),
            Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", null),
            Registry.GetValue(PersonalizeKey, "SystemUsesLightTheme", null),
            Registry.GetValue(PersonalizeKey, "ColorPrevalence", null),
            Registry.GetValue(AccentKey, "AccentPalette", null));
        if (_brushes is not null && theme == Current) return;

        Current = theme;
        var brushes = new ResourceDictionary { ["WebVisibility"] = theme == ThemeKind.Oled ? Visibility.Visible : Visibility.Collapsed };
        foreach (var (key, light, dark, oled) in Palette)
        {
            var hex = theme switch { ThemeKind.Light => light, ThemeKind.Dark => dark, _ => oled };
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            brushes[key] = brush;
        }

        var app = Application.Current;
        app.Resources.MergedDictionaries.Add(brushes);
        if (_brushes is not null) app.Resources.MergedDictionaries.Remove(_brushes);
        _brushes = brushes;

        foreach (Window window in app.Windows)
            Ui.ApplyWindowFrame(window);
    }

    /// <param name="forced">NEONEKKI_THEME: light, dark or oled. Anything else follows Windows.</param>
    /// <param name="palette">AccentPalette: 8 RGBA entries. Windows paints the taskbar from entries 4 and 5.</param>
    public static ThemeKind Resolve(string? forced, object? appsUseLight, object? systemUsesLight, object? colorPrevalence, object? palette)
    {
        switch (forced?.Trim().ToLowerInvariant())
        {
            case "light": return ThemeKind.Light;
            case "dark": return ThemeKind.Dark;
            case "oled": return ThemeKind.Oled;
        }

        if (appsUseLight is not 0) return ThemeKind.Light;

        var taskbarIsBlack = systemUsesLight is 0 && colorPrevalence is 1
            && palette is byte[] { Length: >= 32 } rgba
            && rgba.AsSpan(16, 3).IndexOfAnyExcept((byte)0) < 0
            && rgba.AsSpan(20, 3).IndexOfAnyExcept((byte)0) < 0;
        return taskbarIsBlack ? ThemeKind.Oled : ThemeKind.Dark;
    }
}
