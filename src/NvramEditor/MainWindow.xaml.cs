using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
            MaximizeIcon.Text = "\uE923";
            MaximizeBtn.ToolTip = "Restore";
        }
        else
        {
            RootGrid.Margin = new Thickness(0);
            MaximizeIcon.Text = "\uE922";
            MaximizeBtn.ToolTip = "Maximize";
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_vm.IsBusy)
        {
            var busyConfirm = MessageBox.Show(this,
                "A BIOS operation is currently in progress. Closing now could interrupt it.\n\nClose anyway?",
                "Operation In Progress",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (busyConfirm != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        if (!ConfirmDiscardUnsavedChanges("closing"))
        {
            e.Cancel = true;
        }
    }

    private bool ConfirmDiscardUnsavedChanges(string actionDescription)
    {
        if (!_vm.HasModified)
            return true;

        var result = MessageBox.Show(this,
            $"You have {_vm.ModifiedCount} unsaved change(s).\n\nWould you like to save before {actionDescription}?",
            "Unsaved Changes",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.Cancel)
            return false;

        if (result == MessageBoxResult.Yes)
            return SaveFile(forceSaveAs: false);

        return true;
    }

    private void QuestionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (InspectorPanel.Visibility != Visibility.Visible) return;

        var fade = new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slide = new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(140))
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
            if (_vm.SelectedQuestion is not null)
                QuestionsGrid.ScrollIntoView(_vm.SelectedQuestion);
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
        _vm.StatusMessage = _vm.HasAmiDriver
            ? $"Using SCEWIN at {dlg.FileName}"
            : $"Using SCEWIN at {dlg.FileName} (warning: amifldrv64.sys not found in folder)";
        return dlg.FileName;
    }

    private async void ReadFromBios_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscardUnsavedChanges("reading from BIOS"))
            return;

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

    private void ToolsMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = ToolsBtn,
            Placement = PlacementMode.Bottom
        };

        var saveAs = new MenuItem { Header = "Save As...", InputGestureText = "Ctrl+Shift+S", IsEnabled = _vm.CanEditDocument };
        saveAs.Click += (_, _) => SaveFile(forceSaveAs: true);
        menu.Items.Add(saveAs);

        // Recent Files submenu
        var recentMenu = new MenuItem { Header = "Recent Files", IsEnabled = _vm.HasRecentFiles };
        foreach (var recentPath in _vm.RecentFiles)
        {
            var item = new MenuItem
            {
                Header = Path.GetFileName(recentPath),
                ToolTip = recentPath
            };
            var captured = recentPath;
            item.Click += (_, _) =>
            {
                if (ConfirmDiscardUnsavedChanges("opening another file"))
                    LoadPath(captured);
            };
            recentMenu.Items.Add(item);
        }
        menu.Items.Add(recentMenu);

        menu.Items.Add(new Separator());

        var compareItem = new MenuItem { Header = "Compare with Another File...", IsEnabled = _vm.CanEditDocument };
        compareItem.Click += (_, _) => CompareWithFile();
        menu.Items.Add(compareItem);

        var exportModItem = new MenuItem { Header = "Export Modified as Tweaks Profile (.json)...", IsEnabled = _vm.HasModified };
        exportModItem.Click += (_, _) => ExportTweaksProfile(modifiedOnly: true);
        menu.Items.Add(exportModItem);

        var exportNonDefItem = new MenuItem { Header = "Export All Non-Default as Tweaks Profile (.json)...", IsEnabled = _vm.CanEditDocument && _vm.NonDefaultCount > 0 };
        exportNonDefItem.Click += (_, _) => ExportTweaksProfile(modifiedOnly: false);
        menu.Items.Add(exportNonDefItem);

        var importProfileItem = new MenuItem { Header = "Import & Apply Tweaks Profile (.json)...", IsEnabled = _vm.CanEditDocument };
        importProfileItem.Click += (_, _) => ImportTweaksProfile();
        menu.Items.Add(importProfileItem);

        menu.Items.Add(new Separator());

        var copyDiffItem = new MenuItem { Header = "Copy Change Summary", IsEnabled = _vm.HasModified };
        copyDiffItem.Click += CopyDiff_Click;
        menu.Items.Add(copyDiffItem);

        var revertAllItem = new MenuItem { Header = "Revert All Unsaved Changes", IsEnabled = _vm.HasModified };
        revertAllItem.Click += RevertAll_Click;
        menu.Items.Add(revertAllItem);

        menu.Items.Add(new Separator());

        var openBackupsItem = new MenuItem { Header = "Open Backups Folder" };
        openBackupsItem.Click += OpenBackupsFolder_Click;
        menu.Items.Add(openBackupsItem);

        menu.IsOpen = true;
    }

    private void OpenFile()
    {
        if (!ConfirmDiscardUnsavedChanges("opening another file"))
            return;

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

    private bool SaveFile(bool forceSaveAs)
    {
        if (!_vm.HasDocument) return false;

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
                return false;

            targetPath = dlg.FileName;
        }

        try
        {
            _vm.SaveTo(targetPath);
            if (_vm.SelectedQuestion is not null)
                QuestionsGrid.ScrollIntoView(_vm.SelectedQuestion);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to save '{targetPath}':\n{ex.Message}", "Save Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => _vm.Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => _vm.Redo();

    private void ReviewChanges_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasDocument) return;
        var win = new ReviewDiffWindow(_vm, () => ExportTweaksProfile(modifiedOnly: true))
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void CompareWithFile()
    {
        if (_vm.Document is null) return;

        var dlg = new OpenFileDialog
        {
            Title = "Select Another NVRAM File to Compare Against",
            Filter = "SCEWIN NVRAM files (*.txt)|*.txt|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(ScewinRunner.BackupsDir) ? ScewinRunner.BackupsDir : null
        };

        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            var otherDoc = ScewinParser.ParseFile(dlg.FileName);
            var diffs = NvramComparer.Compare(_vm.Document, otherDoc);
            if (diffs.Count == 0)
            {
                MessageBox.Show(this,
                    $"No differences found between {_vm.FileNameDisplay} and {Path.GetFileName(dlg.FileName)}.",
                    "Files Match",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var win = new ReviewDiffWindow(_vm, dlg.FileName, diffs) { Owner = this };
            win.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to compare file:\n{ex.Message}", "Compare Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportTweaksProfile(bool modifiedOnly)
    {
        if (_vm.Document is null) return;

        var dlg = new SaveFileDialog
        {
            Title = modifiedOnly ? "Export Modified Tweaks Profile" : "Export Non-Default Tweaks Profile",
            Filter = "OpenNVRAM Tweak Profile (*.json)|*.json",
            FileName = $"nvram_tweaks_{DateTime.Now:yyyyMMdd}.json"
        };

        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            var profile = NvramProfileService.CreateProfile(
                _vm.Document,
                Path.GetFileNameWithoutExtension(dlg.FileName),
                modifiedOnly);

            var json = NvramProfileService.SerializeProfile(profile);
            File.WriteAllText(dlg.FileName, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            _vm.StatusMessage = $"Exported {profile.Entries.Count} setting(s) to {Path.GetFileName(dlg.FileName)}.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to export profile:\n{ex.Message}", "Export Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportTweaksProfile(string? filePath = null)
    {
        if (_vm.Document is null) return;

        if (string.IsNullOrWhiteSpace(filePath))
        {
            var dlg = new OpenFileDialog
            {
                Title = "Import & Apply Tweaks Profile",
                Filter = "OpenNVRAM Tweak Profile (*.json)|*.json|All files (*.*)|*.*"
            };

            if (dlg.ShowDialog(this) != true)
                return;

            filePath = dlg.FileName;
        }

        try
        {
            var json = File.ReadAllText(filePath, Encoding.UTF8);
            var profile = NvramProfileService.DeserializeProfile(json);
            ProfileApplyResult? result = null;

            _vm.ExecuteBatchModelMutation(
                $"Apply profile '{profile.Name}'",
                () => result = NvramProfileService.ApplyProfile(_vm.Document, profile));

            if (result is null) return;

            _vm.StatusMessage = $"Profile '{profile.Name}': {result.AppliedCount} applied, {result.UnchangedCount} unchanged, {result.SkippedCount} skipped.";

            var previewLines = string.Join("\n", result.Messages.Take(15));
            if (result.Messages.Count > 15)
                previewLines += $"\n...and {result.Messages.Count - 15} more.";

            MessageBox.Show(this,
                $"Applied profile '{profile.Name}'.\n\nApplied: {result.AppliedCount}\nUnchanged: {result.UnchangedCount}\nSkipped: {result.SkippedCount}" +
                (string.IsNullOrWhiteSpace(previewLines) ? string.Empty : $"\n\n{previewLines}"),
                "Tweaks Profile Applied",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to import profile:\n{ex.Message}", "Import Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenBackupsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ScewinRunner.BackupsDir);
            Process.Start(new ProcessStartInfo
            {
                FileName = ScewinRunner.BackupsDir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open backups folder:\n{ex.Message}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RevertAll_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.ModifiedCount == 0) return;

        var result = MessageBox.Show(this,
            $"Revert all {_vm.ModifiedCount} unsaved change(s)? (You can still Undo with Ctrl+Z.)",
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

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _vm.SearchText = string.Empty;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            QuestionsGrid.Focus();
            e.Handled = true;
        }
    }

    private void CopyRawBlock_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is null) return;
        Clipboard.SetText(_vm.SelectedQuestion.RawPreview);
        _vm.StatusMessage = $"Copied raw block for '{_vm.SelectedQuestion.SetupQuestion}'.";
    }

    private void TogglePinSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is null) return;
        _vm.SelectedQuestion.IsPinned = !_vm.SelectedQuestion.IsPinned;
        _vm.StatusMessage = _vm.SelectedQuestion.IsPinned
            ? $"Pinned '{_vm.SelectedQuestion.SetupQuestion}'."
            : $"Unpinned '{_vm.SelectedQuestion.SetupQuestion}'.";
    }

    private void ContextPin_Click(object sender, RoutedEventArgs e) => TogglePinSelected_Click(sender, e);

    private void ContextCopyName_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is null) return;
        Clipboard.SetText(_vm.SelectedQuestion.SetupQuestion);
        _vm.StatusMessage = $"Copied '{_vm.SelectedQuestion.SetupQuestion}'.";
    }

    private void ContextCopyTokenOffset_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is null) return;
        var text = $"Token={_vm.SelectedQuestion.Token}, Offset={_vm.SelectedQuestion.Offset}";
        Clipboard.SetText(text);
        _vm.StatusMessage = $"Copied {text}.";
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
        var hasFiles = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        DragOverlay.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        DragOverlay.Visibility = Visibility.Collapsed;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        DragOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            var dropped = files[0];
            if (string.Equals(Path.GetExtension(dropped), ".json", StringComparison.OrdinalIgnoreCase))
            {
                if (_vm.HasDocument)
                {
                    ImportTweaksProfile(dropped);
                }
                else
                {
                    MessageBox.Show(this, "Load an nvram.txt file first before dropping a .json tweak profile.",
                        "No NVRAM Loaded", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return;
            }

            if (ConfirmDiscardUnsavedChanges("opening another file"))
            {
                LoadPath(dropped);
            }
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;

        if (mods == ModifierKeys.Control && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.O)
        {
            OpenFile();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.S)
        {
            SaveFile(forceSaveAs: false);
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            SaveFile(forceSaveAs: true);
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.D)
        {
            ReviewChanges_Click(sender, e);
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.Z && Keyboard.FocusedElement is not TextBox)
        {
            _vm.Undo();
            e.Handled = true;
        }
        else if (((mods == ModifierKeys.Control && e.Key == Key.Y) ||
                  (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z)) &&
                 Keyboard.FocusedElement is not TextBox)
        {
            _vm.Redo();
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
