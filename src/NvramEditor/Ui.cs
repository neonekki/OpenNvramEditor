using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using NvramEditor.ViewModels;

namespace NvramEditor;

internal static class Ui
{
    /// <summary>Colors the native title bar. Unsupported attributes on older Windows return an error code and change nothing.</summary>
    public static void ApplyDarkTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var dark = 1;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        var caption = 0x000D0B0B; // BGR of the BgWindow brush
        DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR, Windows 11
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
