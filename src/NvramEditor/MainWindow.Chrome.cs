using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace NvramEditor;

/// <summary>The custom title bar. WindowChrome does drag, double-click, resize and the system menu.</summary>
public partial class MainWindow
{
    private const string RepoUrl = "https://github.com/neonekki/OpenNvramEditor";

    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_NCCALCSIZE = 0x0083;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_NCMOUSEMOVE = 0x00A0;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int WM_NCLBUTTONUP = 0x00A2;
    private const int WM_NCLBUTTONDBLCLK = 0x00A3;
    private const int WM_NCMOUSELEAVE = 0x02A2;
    private const int HTMAXBUTTON = 9;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Ui.ApplyWindowFrame(this);
        VersionText.Text = $"v{typeof(App).Assembly.GetName().Version!.ToString(3)}";

        // The icon file has a hand-tuned image per size. An Image element would scale the first one.
        var pixels = AppIcon.Width * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        AppIcon.Source = ((BitmapFrame)Icon).Decoder.Frames.OrderBy(f => f.PixelWidth).First(f => f.PixelWidth >= pixels);

        // After base, so this hook runs before the one of WindowChrome.
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_SETTINGCHANGE when lParam != 0 && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet":
                Theme.Refresh();
                break;

            // A maximized window hangs over the edges of its monitor by the frame size. Keep the content inside.
            case WM_NCCALCSIZE when wParam != 0 && IsZoomed(hwnd):
                var dpi = GetDpiForWindow(hwnd);
                var frame = GetSystemMetricsForDpi(92, dpi); // SM_CXPADDEDBORDER
                var frameX = frame + GetSystemMetricsForDpi(32, dpi); // SM_CXSIZEFRAME
                var frameY = frame + GetSystemMetricsForDpi(33, dpi); // SM_CYSIZEFRAME
                var rect = Marshal.PtrToStructure<RECT>(lParam);
                rect.Left += frameX;
                rect.Top += frameY;
                rect.Right -= frameX;
                rect.Bottom -= frameY;
                // shortcut: an auto-hidden taskbar needs free pixels to slide in, and Windows 11 only offers the bottom edge
                var taskbar = new APPBARDATA { Size = Marshal.SizeOf<APPBARDATA>() };
                if ((SHAppBarMessage(4, ref taskbar) & 1) != 0) // ABM_GETSTATE, ABS_AUTOHIDE
                    rect.Bottom -= 2;
                Marshal.StructureToPtr(rect, lParam, false);
                handled = true;
                break;

            // Snap Layouts opens for the area that reports itself as the maximize button, so its mouse input arrives here.
            case WM_NCHITTEST when IsOverMaximize(lParam):
                handled = true;
                return HTMAXBUTTON;

            case WM_NCMOUSEMOVE when wParam == HTMAXBUTTON:
                if (MaximizeBtn.Tag is null)
                {
                    MaximizeBtn.Tag = "Hover";
                    var track = new TRACKMOUSEEVENT { Size = Marshal.SizeOf<TRACKMOUSEEVENT>(), Flags = 0x12, Hwnd = hwnd }; // TME_LEAVE | TME_NONCLIENT
                    TrackMouseEvent(ref track);
                }
                break;

            case WM_NCMOUSEMOVE:
            case WM_NCMOUSELEAVE:
                MaximizeBtn.Tag = null;
                break;

            case WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK when wParam == HTMAXBUTTON:
                MaximizeBtn.Tag = "Pressed";
                handled = true;
                break;

            case WM_NCLBUTTONUP when wParam == HTMAXBUTTON:
                if (MaximizeBtn.Tag is "Pressed") ToggleMaximize();
                MaximizeBtn.Tag = null;
                handled = true;
                break;
        }
        return 0;
    }

    private bool IsOverMaximize(IntPtr lParam)
    {
        if (!MaximizeBtn.IsVisible || PresentationSource.FromVisual(MaximizeBtn) is null) return false;
        // Signed: monitors left of or above the main one have negative coordinates.
        var p = MaximizeBtn.PointFromScreen(new Point((short)lParam, (short)(lParam >> 16)));
        return p.X >= 0 && p.X < MaximizeBtn.ActualWidth && p.Y >= 0 && p.Y < MaximizeBtn.ActualHeight;
    }

    private void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void CloseWindow_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void GitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(RepoUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError("The page could not be opened", RepoUrl, ex.Message);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT { public int Size, Flags; public IntPtr Hwnd; public int HoverTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA { public int Size; public IntPtr Hwnd; public int Callback, Edge; public RECT Rect; public IntPtr Param; }

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("user32.dll")]
    private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT track);

    [DllImport("shell32.dll")]
    private static extern nint SHAppBarMessage(int message, ref APPBARDATA data);
}
