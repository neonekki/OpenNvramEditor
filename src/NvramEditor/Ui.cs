using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using NvramEditor.ViewModels;

namespace NvramEditor;

internal static class Ui
{
    /// <summary>Makes the native frame follow the theme. Unsupported attributes on older Windows return an error code and change nothing.</summary>
    public static void ApplyWindowFrame(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0) return;

        SetAttribute(20, Theme.Current == ThemeKind.Light ? 0 : 1); // DWMWA_USE_IMMERSIVE_DARK_MODE
        if (WindowChrome.GetWindowChrome(window) is null)
        {
            var color = ((SolidColorBrush)window.FindResource("BgLayer")).Color;
            SetAttribute(35, color.R | color.G << 8 | color.B << 16); // DWMWA_CAPTION_COLOR, Windows 11
            return;
        }

        SetAttribute(33, 2); // DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND
        var mica = Theme.Current != ThemeKind.Oled;
        var supported = SetAttribute(38, mica ? 2 : 1); // DWMWA_SYSTEMBACKDROP_TYPE: Mica or none
        if (mica && supported)
            window.Background = Brushes.Transparent;
        else
            window.SetResourceReference(Control.BackgroundProperty, "BgWindow");

        bool SetAttribute(int attribute, int value) => DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)) == 0;
    }

    /// <summary>The clipboard throws while another app holds it.</summary>
    public static void Copy(MainViewModel vm, string text, string what)
    {
        try
        {
            Clipboard.SetText(text);
            vm.StatusMessage = $"Copied {what}.";
        }
        catch (ExternalException)
        {
            vm.StatusMessage = "Nothing copied: another app is using the clipboard. Try again.";
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}

/// <summary>Binds a radio button to one value of an enum property.</summary>
public sealed class EnumMatchConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value, parameter);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : Binding.DoNothing;
}

public sealed class FileNameConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Path.GetFileName(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
