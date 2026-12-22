using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;
using NvramEditor.Core;
using NvramEditor.ViewModels;

namespace NvramEditor;

public partial class MainWindow : Window
{
    private const string NvramFilter = "SCEWIN NVRAM files (*.txt)|*.txt|All files (*.*)|*.*";
    private const string ProfileFilter = "OpenNVRAM profile (*.json)|*.json";

    private readonly MainViewModel _vm = new();

    /// <summary>The newest backups, shown in the rail and in the empty state.</summary>
    public ObservableCollection<string> Backups { get; } = [];

    public MainWindow(string? startupFile = null)
    {
        InitializeComponent();
        DataContext = _vm;
        MoreBtn.ContextMenu.DataContext = _vm;

        Loaded += (_, _) =>
        {
            RefreshBackups();
            if (File.Exists(startupFile))
                LoadPath(startupFile);
        };
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_vm.IsBusy)
        {
            var choice = AppDialog.Ask(this, "SCEWIN is still running",
                "The app is reading or writing the BIOS. If you close it now, you will not see the result.",
                confirm: "Close anyway", cancel: "Keep open", danger: true);
            if (choice != DialogChoice.Confirm)
            {
                e.Cancel = true;
                return;
            }
        }

        e.Cancel = !ConfirmDiscardUnsavedChanges("Save your changes before closing?");
    }

    private bool ConfirmDiscardUnsavedChanges(string title)
    {
        if (!_vm.HasModified)
            return true;

        return AppDialog.Ask(this, title,
                $"{Count(_vm.ModifiedCount, "change")} in {_vm.FileNameDisplay} not saved yet.",
                confirm: "Save", alternative: "Don't save") switch
            {
                DialogChoice.Confirm => SaveFile(forceSaveAs: false),
                DialogChoice.Alternative => true,
                _ => false
            };
    }

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n:N0} {noun}s";

    /// <summary>Tells duplicate names apart.</summary>
    private static string FullName(QuestionItemViewModel q) =>
        q.HasDuplicateName ? $"{q.SetupQuestion} (token {q.Token}, offset {q.Offset})" : q.SetupQuestion;

    private string InvalidSettingsText() => string.Join("\n\n",
        _vm.GetInvalidQuestions().Select(q => $"{FullName(q)}\nValue: {q.CurrentDisplayValue}\n{q.ValueWarningText}"));

    private void ShowError(string title, string message, string? details = null) =>
        AppDialog.Info(this, title, message, details, isError: true);

    // ---- Files ----

    private void OpenWithPrompt(string path)
    {
        if (ConfirmDiscardUnsavedChanges("Save your changes before opening another file?"))
            LoadPath(path);
    }

    private void LoadPath(string path)
    {
        try
        {
            _vm.LoadFile(path);
            AfterLoad();
        }
        catch (Exception ex)
        {
            ShowError("The file could not be opened", path, ex.Message);
        }
    }

    private void AfterLoad()
    {
        OptionsNav.Tag = _vm.AllQuestions.Count(q => q.IsOptionsKind);
        ValuesNav.Tag = _vm.AllQuestions.Count(q => q.IsValueKind);
        ScrollToSelected();
    }

    private void ScrollToSelected()
    {
        if (_vm.SelectedQuestion is not null)
            QuestionsGrid.ScrollIntoView(_vm.SelectedQuestion);
    }

    private void RefreshBackups()
    {
        Backups.Clear();
        try
        {
            foreach (var path in ScewinRunner.ListBackups().Take(5))
                Backups.Add(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _vm.StatusMessage = $"The backups folder could not be read: {ex.Message}";
        }
    }

    private void FileLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: string path })
            OpenWithPrompt(path);
    }

    private void Open_Click(object sender, RoutedEventArgs e) => OpenFile();

    private void OpenFile()
    {
        var dlg = new OpenFileDialog { Title = "Open SCEWIN nvram.txt", Filter = NvramFilter };
        if (dlg.ShowDialog(this) == true)
            OpenWithPrompt(dlg.FileName);
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveFile(forceSaveAs: false);
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveFile(forceSaveAs: true);

    private bool SaveFile(bool forceSaveAs)
    {
        if (!_vm.HasDocument) return false;

        if (_vm.HasInvalid && AppDialog.Ask(this,
                $"Save with {Count(_vm.InvalidCount, "invalid value")}?",
                "SCEWIN may refuse this file or write a wrong value.",
                confirm: "Save anyway", details: InvalidSettingsText(), danger: true) != DialogChoice.Confirm)
            return false;

        var targetPath = _vm.GetCurrentFilePath();
        if (forceSaveAs || string.IsNullOrWhiteSpace(targetPath))
        {
            var dlg = new SaveFileDialog
            {
                Title = "Save SCEWIN nvram.txt",
                Filter = NvramFilter,
                FileName = string.IsNullOrWhiteSpace(targetPath) ? "nvram.txt" : Path.GetFileName(targetPath)
            };

            if (dlg.ShowDialog(this) != true)
                return false;

            targetPath = dlg.FileName;
        }

        try
        {
            _vm.SaveTo(targetPath);
            ScrollToSelected();
            return true;
        }
        catch (Exception ex)
        {
            ShowError("The file was not saved", targetPath, ex.Message);
            return false;
        }
    }

    // ---- BIOS ----

    private void LocateScewin_Click(object sender, RoutedEventArgs e) => PromptForScewinPath();

    private string? EnsureScewinPath()
    {
        if (_vm.IsScewinFound)
            return _vm.ScewinPath;

        if (ScewinRunner.FindScewinExecutable() is { } detected)
        {
            _vm.ScewinPath = detected;
            return detected;
        }

        var choice = AppDialog.Ask(this, "SCEWIN_64.exe not found",
            "The app needs SCEWIN_64.exe to read and write the BIOS. It was not found next to OpenNvramEditor.exe.",
            confirm: "Locate SCEWIN");
        return choice == DialogChoice.Confirm ? PromptForScewinPath() : null;
    }

    private string? PromptForScewinPath()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select SCEWIN_64.exe",
            Filter = "SCEWIN (SCEWIN*.exe)|SCEWIN*.exe|Programs (*.exe)|*.exe"
        };

        if (dlg.ShowDialog(this) != true)
            return null;

        try
        {
            ScewinRunner.SaveScewinPath(dlg.FileName);
        }
        catch (Exception ex)
        {
            ShowError("The SCEWIN location was not saved", "It is used until you close the app.", ex.Message);
        }

        _vm.ScewinPath = dlg.FileName;
        _vm.StatusMessage = _vm.HasAmiDriver
            ? $"Using {dlg.FileName}"
            : $"Using {dlg.FileName}. Warning: amifldrv64.sys is not in the same folder.";
        return dlg.FileName;
    }

    private async void ReadFromBios_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!ConfirmDiscardUnsavedChanges("Save your changes before reading from the BIOS?")) return;
            if (EnsureScewinPath() is not { } scewin) return;

            var extractPath = Path.Combine(ScewinRunner.ExtractsDir, $"bios_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            _vm.IsBusy = true;
            _vm.StatusMessage = "Reading settings from the BIOS. Accept the Windows permission prompt.";

            var result = await ScewinRunner.ExportFromBiosAsync(scewin, extractPath);
            _vm.IsBusy = false;
            if (!result.Success)
            {
                _vm.StatusMessage = "The BIOS settings were not read.";
                ShowError("The BIOS settings were not read", "Nothing was changed.", LogOrExitCode(result.OutputLog, result.ExitCode));
                return;
            }

            _vm.LoadFile(extractPath);
            AfterLoad();
            _vm.StatusMessage = $"Read {_vm.TotalCount:N0} settings from the BIOS.";
        }
        catch (Exception ex)
        {
            _vm.StatusMessage = "The BIOS settings were not read.";
            ShowError("The BIOS settings were not read", "Nothing was changed.", ex.Message);
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    private static string LogOrExitCode(string log, int exitCode) =>
        string.IsNullOrWhiteSpace(log) ? $"SCEWIN exit code: {exitCode}" : log;

    private async void ApplyToBios_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ApplyToBiosAsync();
        }
        catch (Exception ex)
        {
            _vm.StatusMessage = "Apply to BIOS stopped with an error.";
            ShowError("Apply to BIOS stopped with an error", "Read from BIOS to check the current settings before you restart.", ex.Message);
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    private async Task ApplyToBiosAsync()
    {
        if (_vm.Document is not { } doc) return;

        if (_vm.HasInvalid)
        {
            ShowError($"Fix {Count(_vm.InvalidCount, "invalid value")} first",
                "Nothing was written to the BIOS.", InvalidSettingsText());
            return;
        }

        if (EnsureScewinPath() is not { } scewin) return;

        var changes = _vm.GetModifiedQuestions()
            .Select(q => new ChangeRow(FullName(q), q.OriginalDisplayValue, q.CurrentDisplayValue))
            .ToList();
        var title = changes.Count > 0 ? $"Apply {Count(changes.Count, "change")} to the BIOS?" : "Write this file to the BIOS?";
        var message =
            (changes.Count > 0 ? string.Empty : "You changed nothing in this session. ") +
            $"SCEWIN writes all {_vm.TotalCount:N0} settings of {_vm.FileNameDisplay}. " +
            "A backup of the live BIOS is taken first. If the backup fails, nothing is written. A wrong value can stop this PC from booting.";

        if (AppDialog.Ask(this, title, message,
                confirm: changes.Count > 0 ? $"Apply {Count(changes.Count, "change")}" : "Write file",
                changes: changes, danger: true) != DialogChoice.Confirm)
            return;

        var result = await RunApplyAsync(scewin, doc, ignoreCrcMismatch: false);

        if (result.Status == BiosApplyStatus.CrcMismatch)
        {
            _vm.StatusMessage = "Nothing was written: the file does not match this BIOS.";
            if (AppDialog.Ask(this, "This file comes from another BIOS",
                    "The HIICrc32 of the file differs from the live BIOS. The file comes from another BIOS version or another board. " +
                    "Its offsets can point at different settings here, and applying it can stop this PC from booting. Nothing was written yet.",
                    confirm: "Apply anyway", details: result.OutputLog, danger: true) != DialogChoice.Confirm)
                return;

            result = await RunApplyAsync(scewin, doc, ignoreCrcMismatch: true);
        }

        ReportApplyResult(result);
    }

    private async Task<BiosApplyResult> RunApplyAsync(string scewin, NvramDocument doc, bool ignoreCrcMismatch)
    {
        _vm.IsBusy = true;
        _vm.StatusMessage = "Backing up and writing the BIOS. Accept the Windows permission prompt and do not turn off the PC.";
        try
        {
            return await ScewinRunner.ApplyToBiosAsync(scewin, doc, ignoreCrcMismatch);
        }
        finally
        {
            _vm.IsBusy = false;
            RefreshBackups();
        }
    }

    private void ReportApplyResult(BiosApplyResult result)
    {
        var log = LogOrExitCode(result.OutputLog, result.ExitCode);
        var backup = result.BackupPath is null ? string.Empty : $"\n\nBackup of the previous settings: {result.BackupPath}";

        switch (result.Status)
        {
            case BiosApplyStatus.Applied:
                string? saveError = null;
                if (_vm.IsLiveExtract)
                {
                    try { _vm.SaveTo(_vm.GetCurrentFilePath()!); }
                    catch (Exception ex) { saveError = ex.Message; }
                }

                var restart = "Restart the PC to use the new settings." + backup +
                    (saveError is null ? string.Empty : $"\n\nThe open document was not saved: {saveError}");
                _vm.StatusMessage = result.HasWarnings
                    ? "Applied to the BIOS with warnings. Check the SCEWIN log."
                    : "Applied to the BIOS. Restart the PC to use the new settings.";
                if (result.HasWarnings)
                    ShowError("Applied, but SCEWIN reported warnings",
                        "Some settings may not have been written. Read the log before you restart. " + restart, log);
                else
                    AppDialog.Info(this, "Applied to the BIOS", restart, result.OutputLog, isError: saveError is not null);
                break;

            case BiosApplyStatus.BackupFailed:
                _vm.StatusMessage = "Nothing was written: the backup failed.";
                ShowError("The backup failed", "Nothing was written to the BIOS. The app only writes after a complete backup.", log);
                break;

            case BiosApplyStatus.CrcMismatch: // only reached if the check fails again after "Apply anyway"
                _vm.StatusMessage = "Nothing was written: the file does not match this BIOS.";
                ShowError("This file comes from another BIOS", "Nothing was written to the BIOS.", log);
                break;

            case BiosApplyStatus.ImportFailed:
                _vm.StatusMessage = "SCEWIN reported an error while writing the BIOS.";
                ShowError("Writing the BIOS failed",
                    "Some settings may have been written. Read from BIOS to check before you restart. " +
                    "To go back, open the backup and apply it." + backup, log);
                break;

            case BiosApplyStatus.Cancelled:
                _vm.StatusMessage = "Nothing was written: the Windows permission prompt was declined.";
                break;

            default:
                _vm.StatusMessage = "Nothing was written: SCEWIN did not start.";
                ShowError("SCEWIN did not start", "Nothing was written to the BIOS.", log);
                break;
        }
    }

    // ---- Changes, compare, profiles ----

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var menu = MoreBtn.ContextMenu;
        menu.PlacementTarget = MoreBtn;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => _vm.Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => _vm.Redo();
    private void ReviewChanges_Click(object sender, RoutedEventArgs e) => ReviewChanges();

    private void ReviewChanges()
    {
        if (!_vm.HasDocument) return;
        new ReviewDiffWindow(_vm, () => ExportProfile(modifiedOnly: true)) { Owner = this }.ShowDialog();
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Document is null) return;

        var dlg = new OpenFileDialog
        {
            Title = "Select the file to compare with",
            Filter = NvramFilter,
            InitialDirectory = Directory.Exists(ScewinRunner.BackupsDir) ? ScewinRunner.BackupsDir : null
        };
        if (dlg.ShowDialog(this) != true) return;

        List<NvramDiffEntry> diffs;
        try
        {
            diffs = NvramComparer.Compare(_vm.Document, ScewinParser.ParseFile(dlg.FileName));
        }
        catch (Exception ex)
        {
            ShowError("The file could not be compared", dlg.FileName, ex.Message);
            return;
        }

        if (diffs.Count == 0)
            AppDialog.Info(this, "No differences", $"{_vm.FileNameDisplay} and {Path.GetFileName(dlg.FileName)} have the same settings.");
        else
            new ReviewDiffWindow(_vm, dlg.FileName, diffs) { Owner = this }.ShowDialog();
    }

    private void ExportModified_Click(object sender, RoutedEventArgs e) => ExportProfile(modifiedOnly: true);
    private void ExportNonDefault_Click(object sender, RoutedEventArgs e) => ExportProfile(modifiedOnly: false);

    private void ExportProfile(bool modifiedOnly)
    {
        if (_vm.Document is null) return;

        var dlg = new SaveFileDialog
        {
            Title = modifiedOnly ? "Export changes as profile" : "Export non-default settings as profile",
            Filter = ProfileFilter,
            FileName = $"nvram_tweaks_{DateTime.Now:yyyyMMdd}.json"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var profile = NvramProfileService.CreateProfile(
                _vm.Document, Path.GetFileNameWithoutExtension(dlg.FileName), modifiedOnly);
            File.WriteAllText(dlg.FileName, NvramProfileService.SerializeProfile(profile));
            _vm.StatusMessage = $"Exported {Count(profile.Entries.Count, "setting")} to {Path.GetFileName(dlg.FileName)}.";
        }
        catch (Exception ex)
        {
            ShowError("The profile was not exported", dlg.FileName, ex.Message);
        }
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Import profile", Filter = ProfileFilter + "|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) == true)
            ImportProfile(dlg.FileName);
    }

    private void ImportProfile(string path)
    {
        if (_vm.Document is not { } doc) return;

        try
        {
            var profile = NvramProfileService.DeserializeProfile(File.ReadAllText(path));
            ProfileApplyResult? result = null;
            _vm.ExecuteBatchModelMutation($"Apply profile '{profile.Name}'",
                () => result = NvramProfileService.ApplyProfile(doc, profile));
            if (result is null) return;

            var counts = $"{result.AppliedCount:N0} changed, {result.UnchangedCount:N0} already set, {result.SkippedCount:N0} skipped.";
            _vm.StatusMessage = $"Profile '{profile.Name}': {counts}";
            AppDialog.Info(this, $"Profile '{profile.Name}' imported",
                $"{counts} The document is changed, the BIOS is not. Undo reverts all of it.",
                string.Join("\n", result.Messages), isError: result.SkippedCount > 0);
        }
        catch (Exception ex)
        {
            ShowError("The profile was not imported", path, ex.Message);
        }
    }

    private void OpenBackupsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ScewinRunner.BackupsDir);
            Process.Start(new ProcessStartInfo(ScewinRunner.BackupsDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError("The backups folder could not be opened", ScewinRunner.BackupsDir, ex.Message);
        }
    }

    private void RevertAll_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.HasModified && AppDialog.Ask(this, $"Revert {Count(_vm.ModifiedCount, "change")}?",
                "All settings go back to their saved values. You can undo this.",
                confirm: $"Revert {Count(_vm.ModifiedCount, "change")}") == DialogChoice.Confirm)
            _vm.RevertAll();
    }

    private void CopyDiff_Click(object sender, RoutedEventArgs e) =>
        Ui.Copy(_vm, _vm.BuildDiffSummary(), "the change summary");

    // ---- Search and grid ----

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        ClearSearch();
        SearchBox.Focus();
    }

    private void ClearSearch()
    {
        SearchBox.Text = string.Empty;
        // The binding waits 150 ms. Pushing now also drops text that is still waiting.
        SearchBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        ClearSearch();
        _vm.FilterMode = QuestionFilterMode.All;
        SearchBox.Focus();
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ClearSearch();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Down)
        {
            SearchBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            FocusGrid();
            e.Handled = true;
        }
    }

    private void FocusGrid()
    {
        if (QuestionsGrid.Items.Count == 0) return;
        var item = QuestionsGrid.SelectedItem ?? QuestionsGrid.Items[0]!;
        QuestionsGrid.SelectedItem = item;
        QuestionsGrid.ScrollIntoView(item);
        QuestionsGrid.CurrentCell = new DataGridCellInfo(item, QuestionsGrid.Columns[1]);
        QuestionsGrid.Focus();
    }

    private void QuestionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => InspectorScroll.ScrollToTop();

    private void QuestionsGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // By default Tab walks through every cell of every row.
        if (e.Key != Key.Tab) return;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
            SearchBox.Focus();
        else if (Keyboard.Modifiers == ModifierKeys.None)
            InspectorScroll.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        else
            return;
        e.Handled = true;
    }

    private void QuestionsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // The inspector shows token and offset too, so a narrow grid gives the space to names and values.
        var visibility = e.NewSize.Width >= 580 ? Visibility.Visible : Visibility.Collapsed;
        if (TokenColumn.Visibility == visibility) return;
        TokenColumn.Visibility = visibility;
        OffsetColumn.Visibility = visibility;
        // The grid does not share out the freed space until a star width is set again.
        foreach (var column in QuestionsGrid.Columns.Where(c => c.Width.IsStar))
            column.Width = new DataGridLength(column.Width.Value, DataGridLengthUnitType.Star);
    }

    private void ContextPin_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is { } q)
            q.IsPinned = !q.IsPinned;
    }

    private void ContextCopyName_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is { } q)
            Ui.Copy(_vm, q.SetupQuestion, $"'{q.SetupQuestion}'");
    }

    private void ContextCopyTokenOffset_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is not { } q) return;
        var text = $"Token={q.Token}, Offset={q.Offset}";
        Ui.Copy(_vm, text, text);
    }

    // ---- Inspector ----

    private void ValueBox_LostFocus(object sender, RoutedEventArgs e) => _vm.EndEditBurst();

    private void RevertSelected_Click(object sender, RoutedEventArgs e) => _vm.SelectedQuestion?.Revert();

    private void ResetSelectedToDefault_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion?.ResetToBiosDefault() == false)
            _vm.StatusMessage = "The BIOS default does not match any option of this setting.";
    }

    private void CopyRawBlock_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedQuestion is { } q)
            Ui.Copy(_vm, q.RawPreview, $"the raw block of '{q.SetupQuestion}'");
    }

    // ---- Drag and drop, shortcuts ----

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        var accept = !_vm.IsBusy && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = accept ? DragDropEffects.Copy : DragDropEffects.None;
        DragOverlay.Visibility = accept ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e) => DragOverlay.Visibility = Visibility.Collapsed;

    private void Window_Drop(object sender, DragEventArgs e)
    {
        DragOverlay.Visibility = Visibility.Collapsed;
        if (_vm.IsBusy || e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files)
            return;

        var path = files[0];
        if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            OpenWithPrompt(path);
        else if (_vm.HasDocument)
            ImportProfile(path);
        else
            AppDialog.Info(this, "Open an nvram.txt file first", "A profile changes the settings of an open document.");
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // An editable text box keeps its own undo and redo.
        var inTextBox = Keyboard.FocusedElement is TextBox { IsReadOnly: false };

        Action? action = (Keyboard.Modifiers, e.Key) switch
        {
            (ModifierKeys.Control, Key.F) => () => { SearchBox.Focus(); SearchBox.SelectAll(); },
            (ModifierKeys.Control, Key.O) => OpenFile,
            (ModifierKeys.Control, Key.S) => () => SaveFile(forceSaveAs: false),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => () => SaveFile(forceSaveAs: true),
            (ModifierKeys.Control, Key.D) => ReviewChanges,
            (ModifierKeys.Control, Key.Z) when !inTextBox => _vm.Undo,
            (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) when !inTextBox => _vm.Redo,
            _ => null
        };
        if (action is null) return;

        e.Handled = true;
        if (!_vm.IsBusy)
            action();
    }
}
