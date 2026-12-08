using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using NvramEditor.Core;
using NvramEditor.ViewModels;

namespace NvramEditor;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        Loaded += (_, _) =>
        {
            AnimateWindowLaunch();

            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && File.Exists(args[1]))
            {
                LoadPath(args[1]);
            }
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyNativeWindowEffects();
    }

    private void ApplyNativeWindowEffects()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var darkMode = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        var cornerPref = 2; // DWMWCP_ROUND (Windows 11)
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        var borderColor = 0x001F1F1F;
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
        {
            target.BackgroundColor = Colors.Transparent;
        }

        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);

        // Windows 11 22H2+: DWMSBT_TRANSIENTWINDOW (3 = Acrylic blur behind)
        var backdropType = 3;
        var hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdropType, sizeof(int));
        if (hr == 0)
            return;

        // Windows 10 fallback: SetWindowCompositionAttribute Acrylic blur
        if (!TryEnableWin10Acrylic(hwnd))
        {
            RootGrid.Background = new SolidColorBrush(Color.FromRgb(0, 0, 0));
        }
    }

    private static bool TryEnableWin10Acrylic(IntPtr hwnd)
    {
        try
        {
            var accent = new ACCENT_POLICY
            {
                AccentState = 4, // ACCENT_ENABLE_ACRYLICBLURBEHIND
                AccentFlags = 2,
                GradientColor = unchecked((int)0xCC000000)
            };

            var size = Marshal.SizeOf(accent);
            var ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new WINDOWCOMPOSITIONATTRIBDATA
                {
                    Attribute = 19, // WCA_ACCENT_POLICY
                    Data = ptr,
                    SizeOfData = size
                };
                return SetWindowCompositionAttribute(hwnd, ref data) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch
        {
            return false;
        }
    }

    private void AnimateWindowLaunch()
    {
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.MinimizeWindow(this);

    private void MaximizeRestore_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void Close_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.CloseWindow(this);

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootGrid.Margin = new Thickness(7);
            MaximizeIcon.Text = "\uE923"; // Restore icon
            MaximizeBtn.ToolTip = "Restore";
        }
        else
        {
            RootGrid.Margin = new Thickness(0);
            MaximizeIcon.Text = "\uE922"; // Maximize icon
            MaximizeBtn.ToolTip = "Maximize";
        }
    }

    private void QuestionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (InspectorPanel.Visibility != Visibility.Visible) return;

        var fade = new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slide = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        InspectorPanel.BeginAnimation(OpacityProperty, fade);
        InspectorTranslate.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void LoadPath(string path)
    {
        try
        {
            _vm.LoadFile(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to load '{path}':\n{ex.Message}", "Load Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e) => OpenFile();

    private void LocateScewin_Click(object sender, RoutedEventArgs e) => PromptForScewinPath();

    private string? EnsureScewinPath()
    {
        if (!string.IsNullOrWhiteSpace(_vm.ScewinPath) && File.Exists(_vm.ScewinPath))
            return _vm.ScewinPath;

        var detected = ScewinRunner.FindScewinExecutable();
        if (detected is not null)
        {
            _vm.ScewinPath = detected;
            return detected;
        }

        var ask = MessageBox.Show(this,
            "SCEWIN_64.exe was not found next to OpenNvramEditor.exe.\n\nWould you like to locate your SCEWIN_64.exe file now?",
            "Locate SCEWIN",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        return ask == MessageBoxResult.Yes ? PromptForScewinPath() : null;
    }

    private string? PromptForScewinPath()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select SCEWIN_64.exe (or SCEWIN.exe)",
            Filter = "SCEWIN Executable (SCEWIN*.exe)|SCEWIN*.exe|Executable files (*.exe)|*.exe"
        };

        if (dlg.ShowDialog(this) != true)
            return null;

        ScewinRunner.SaveScewinPath(dlg.FileName);
        _vm.ScewinPath = dlg.FileName;
        _vm.StatusMessage = $"Using SCEWIN at {dlg.FileName}";
        return dlg.FileName;
    }

    private async void ReadFromBios_Click(object sender, RoutedEventArgs e)
    {
        var scewin = EnsureScewinPath();
        if (scewin is null) return;

        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var extractPath = Path.Combine(ScewinRunner.ExtractsDir, $"bios_{stamp}.txt");

        _vm.IsBusy = true;
        _vm.StatusMessage = "Reading current settings from BIOS (accept UAC prompt if shown)...";

        try
        {
            var result = await ScewinRunner.ExportFromBiosAsync(scewin, extractPath);
            if (!result.Success || !File.Exists(extractPath))
            {
                _vm.StatusMessage = "Failed to read settings from BIOS.";
                var details = string.IsNullOrWhiteSpace(result.OutputLog)
                    ? $"Exit code: {result.ExitCode}"
                    : result.OutputLog;
                MessageBox.Show(this,
                    $"Could not read settings from BIOS.\n\n{details}",
                    "Read from BIOS Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            _vm.LoadFile(extractPath);
            _vm.StatusMessage = $"Loaded {_vm.TotalCount:N0} live settings from your BIOS.";
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    private async void ApplyToBios_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasDocument) return;

        var scewin = EnsureScewinPath();
        if (scewin is null) return;

        var changeCount = _vm.ModifiedCount;
        var promptText = changeCount > 0
            ? $"Apply {changeCount} modified setting(s) to your BIOS?\n\nA backup copy will be saved automatically first. A PC restart is usually required for changes to take effect."
            : "No settings were changed in this session. Still write this file's settings to your BIOS?\n\nA backup copy will be saved automatically first.";

        var confirm = MessageBox.Show(this,
            promptText,
            "Apply Changes to BIOS",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        var targetPath = _vm.GetCurrentFilePath();
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            targetPath = Path.Combine(ScewinRunner.ExtractsDir, $"bios_apply_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            Directory.CreateDirectory(ScewinRunner.ExtractsDir);
        }
        else if (File.Exists(targetPath))
        {
            ScewinRunner.CreateBackup(targetPath);
        }

        try
        {
            _vm.SaveTo(targetPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save file before applying:\n{ex.Message}",
                "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _vm.IsBusy = true;
        _vm.StatusMessage = "Applying settings to BIOS (accept UAC prompt if shown)...";

        try
        {
            var result = await ScewinRunner.ImportToBiosAsync(scewin, targetPath);
            if (result.Success)
            {
                _vm.StatusMessage = "Settings applied to BIOS. Restart your PC for changes to take effect.";
                var logNote = string.IsNullOrWhiteSpace(result.OutputLog)
                    ? string.Empty
                    : $"\n\nSCEWIN output:\n{result.OutputLog}";
                MessageBox.Show(this,
                    $"BIOS settings were applied successfully.\n\nPlease restart your computer for all changes to take effect.{logNote}",
                    "Applied to BIOS",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                _vm.StatusMessage = "Failed to apply settings to BIOS.";
                var details = string.IsNullOrWhiteSpace(result.OutputLog)
                    ? $"Exit code: {result.ExitCode}"
                    : result.OutputLog;
                MessageBox.Show(this,
                    $"Failed to apply settings to BIOS.\n\n{details}",
                    "Apply to BIOS Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    private void OpenFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open SCEWIN nvram.txt",
            Filter = "SCEWIN NVRAM files (*.txt)|*.txt|All files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
        {
            LoadPath(dlg.FileName);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveFile(forceSaveAs: false);

    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveFile(forceSaveAs: true);

    private void SaveFile(bool forceSaveAs)
    {
        if (!_vm.HasDocument) return;

        var targetPath = _vm.GetCurrentFilePath();
        if (forceSaveAs || string.IsNullOrWhiteSpace(targetPath))
        {
            var dlg = new SaveFileDialog
            {
                Title = "Save SCEWIN nvram.txt",
                Filter = "SCEWIN NVRAM files (*.txt)|*.txt|All files (*.*)|*.*",
                FileName = string.IsNullOrWhiteSpace(targetPath)
                    ? "nvram.txt"
                    : Path.GetFileName(targetPath)
            };

            if (dlg.ShowDialog(this) != true)
                return;

            targetPath = dlg.FileName;
        }

        try
        {
            _vm.SaveTo(targetPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to save '{targetPath}':\n{ex.Message}", "Save Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RevertAll_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.ModifiedCount == 0) return;

        var result = MessageBox.Show(this,
            $"Revert all {_vm.ModifiedCount} unsaved change(s)?",
            "Confirm Revert",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            _vm.RevertAll();
        }
    }

    private void CopyDiff_Click(object sender, RoutedEventArgs e)
    {
        var summary = _vm.BuildDiffSummary();
        Clipboard.SetText(summary);
        _vm.StatusMessage = "Copied change summary to clipboard.";
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _vm.SearchText = string.Empty;
        SearchBox.Focus();
    }

    private void CopyRawBlock_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is null) return;
        Clipboard.SetText(_vm.SelectedQuestion.RawPreview);
        _vm.StatusMessage = $"Copied raw block for '{_vm.SelectedQuestion.SetupQuestion}'.";
    }

    private void RevertSelected_Click(object sender, RoutedEventArgs e)
    {
        _vm.SelectedQuestion?.Revert();
    }

    private void ResetSelectedToDefault_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is null) return;
        if (!_vm.SelectedQuestion.ResetToBiosDefault())
        {
            _vm.StatusMessage = "This setting has no matching BIOS Default to reset to.";
        }
    }

    private void FilterChip_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } &&
            Enum.TryParse<QuestionFilterMode>(tag, out var mode))
        {
            _vm.FilterMode = mode;
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            LoadPath(files[0]);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O)
        {
            OpenFile();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            SaveFile(forceSaveAs: false);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            SaveFile(forceSaveAs: true);
            e.Handled = true;
        }
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ACCENT_POLICY
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWCOMPOSITIONATTRIBDATA
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data);
}
