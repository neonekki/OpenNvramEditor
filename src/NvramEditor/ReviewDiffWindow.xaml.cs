using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using NvramEditor.Core;
using NvramEditor.ViewModels;

namespace NvramEditor;

public sealed class DiffRowItem
{
    public required string StatusText { get; init; }
    public required string SetupQuestion { get; init; }
    public required string Token { get; init; }
    public required string Offset { get; init; }
    public required string LeftValue { get; init; }
    public required string RightValue { get; init; }
    public required string ActionLabel { get; init; }
    public required bool CanExecuteAction { get; init; }
    public QuestionItemViewModel? SessionQuestion { get; init; }
    public NvramDiffEntry? CompareEntry { get; init; }
}

public partial class ReviewDiffWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly bool _isCompareMode;
    private readonly string? _compareFileName;
    private readonly Action? _exportProfileCallback;
    private readonly ObservableCollection<DiffRowItem> _rows = [];

    public ReviewDiffWindow(MainViewModel vm, Action exportProfileCallback)
    {
        InitializeComponent();
        _vm = vm;
        _isCompareMode = false;
        _exportProfileCallback = exportProfileCallback;

        Title = "Review Session Changes";
        HeaderTitle.Text = "Review Session Changes";
        StatusColumn.Visibility = Visibility.Collapsed;
        LeftValueColumn.Header = "Original";
        RightValueColumn.Header = "New Value";
        ExportProfileBtn.Visibility = Visibility.Visible;

        LoadSessionChanges();
        DiffGrid.ItemsSource = _rows;
    }

    public ReviewDiffWindow(MainViewModel vm, string otherFilePath, IReadOnlyList<NvramDiffEntry> diffs)
    {
        InitializeComponent();
        _vm = vm;
        _isCompareMode = true;
        _compareFileName = Path.GetFileName(otherFilePath);

        Title = $"Compare with {_compareFileName}";
        HeaderTitle.Text = $"Compare with {_compareFileName}";
        LeftValueColumn.Header = "Current Value";
        RightValueColumn.Header = _compareFileName;
        ApplyAllBtn.Visibility = Visibility.Visible;

        foreach (var d in diffs)
        {
            _rows.Add(new DiffRowItem
            {
                StatusText = d.Status switch
                {
                    NvramDiffStatus.Changed => "Different",
                    NvramDiffStatus.OnlyInCurrent => "Current only",
                    NvramDiffStatus.OnlyInOther => "Other only",
                    _ => ""
                },
                SetupQuestion = d.SetupQuestion,
                Token = d.Token,
                Offset = d.Offset,
                LeftValue = d.CurrentValue,
                RightValue = d.OtherValue,
                ActionLabel = "Use Other",
                CanExecuteAction = d.CanApplyFromOther,
                CompareEntry = d
            });
        }

        var applicableCount = _rows.Count(r => r.CanExecuteAction);
        HeaderSubtitle.Text = $"{_rows.Count} difference(s) found ({applicableCount} can be applied to current document).";
        FooterHint.Text = "Applying differences creates a single undoable action (Ctrl+Z).";
        ApplyAllBtn.IsEnabled = applicableCount > 0;
        DiffGrid.ItemsSource = _rows;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        }
    }

    private void LoadSessionChanges()
    {
        _rows.Clear();
        var modified = _vm.GetModifiedQuestions();
        foreach (var q in modified)
        {
            _rows.Add(new DiffRowItem
            {
                StatusText = "Modified",
                SetupQuestion = q.SetupQuestion,
                Token = q.Token,
                Offset = q.Offset,
                LeftValue = q.OriginalDisplayValue,
                RightValue = q.CurrentDisplayValue,
                ActionLabel = "Revert",
                CanExecuteAction = true,
                SessionQuestion = q
            });
        }

        HeaderSubtitle.Text = _rows.Count == 0
            ? "No unsaved modifications in this session."
            : $"{_rows.Count} setting(s) modified in {_vm.FileNameDisplay}.";
        FooterHint.Text = _rows.Count > 0
            ? "Click Revert on any row to undo that setting's change."
            : string.Empty;
        ExportProfileBtn.IsEnabled = _rows.Count > 0;
    }

    private void RowAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DiffRowItem row }) return;

        if (!_isCompareMode && row.SessionQuestion is not null)
        {
            row.SessionQuestion.Revert();
            LoadSessionChanges();
            return;
        }

        if (_isCompareMode && row.CompareEntry is { CurrentQuestion: not null, OtherQuestion: not null } entry)
        {
            _vm.ExecuteBatchModelMutation(
                $"Apply '{entry.SetupQuestion}' from {_compareFileName}",
                () => NvramComparer.TryApplyValueFrom(entry.CurrentQuestion, entry.OtherQuestion));
            _rows.Remove(row);
            var applicableCount = _rows.Count(r => r.CanExecuteAction);
            HeaderSubtitle.Text = $"{_rows.Count} difference(s) remaining ({applicableCount} applicable).";
            ApplyAllBtn.IsEnabled = applicableCount > 0;
        }
    }

    private void ApplyAll_Click(object sender, RoutedEventArgs e)
    {
        var applicable = _rows.Where(r => r.CanExecuteAction && r.CompareEntry is not null).ToList();
        if (applicable.Count == 0) return;

        _vm.ExecuteBatchModelMutation(
            $"Apply {applicable.Count} difference(s) from {_compareFileName}",
            () =>
            {
                foreach (var row in applicable)
                {
                    var entry = row.CompareEntry!;
                    if (entry.CurrentQuestion is not null && entry.OtherQuestion is not null)
                    {
                        NvramComparer.TryApplyValueFrom(entry.CurrentQuestion, entry.OtherQuestion);
                    }
                }
            });

        foreach (var row in applicable)
            _rows.Remove(row);

        HeaderSubtitle.Text = $"Applied {applicable.Count} difference(s). {_rows.Count} non-applicable difference(s) remaining.";
        ApplyAllBtn.IsEnabled = false;
        _vm.StatusMessage = $"Applied {applicable.Count} setting(s) from {_compareFileName}.";
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        _exportProfileCallback?.Invoke();
    }

    private void CopySummary_Click(object sender, RoutedEventArgs e)
    {
        if (!_isCompareMode)
        {
            Clipboard.SetText(_vm.BuildDiffSummary());
            _vm.StatusMessage = "Copied change summary to clipboard.";
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"OpenNVRAM Compare: {_vm.FileNameDisplay} vs {_compareFileName} ({_rows.Count} differences)");
        sb.AppendLine(new string('-', 60));
        foreach (var r in _rows)
        {
            sb.AppendLine($"[{r.StatusText}] {r.SetupQuestion} [Token={r.Token}, Offset={r.Offset}]");
            sb.AppendLine($"  Current: {r.LeftValue}");
            sb.AppendLine($"  Other:   {r.RightValue}");
        }
        Clipboard.SetText(sb.ToString());
        _vm.StatusMessage = "Copied comparison summary to clipboard.";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
