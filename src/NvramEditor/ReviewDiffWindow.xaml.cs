using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using NvramEditor.Core;
using NvramEditor.ViewModels;

namespace NvramEditor;

public sealed record DiffRowItem
{
    public required string StatusText { get; init; }
    public required string SetupQuestion { get; init; }
    public required string Token { get; init; }
    public required string Offset { get; init; }
    public required string LeftValue { get; init; }
    public required string RightValue { get; init; }
    public required string ActionLabel { get; init; }
    public required bool CanExecuteAction { get; init; }
    public bool Failed { get; init; }
    public QuestionItemViewModel? SessionQuestion { get; init; }
    public NvramDiffEntry? CompareEntry { get; init; }
}

public partial class ReviewDiffWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly string? _compareFileName; // null when reviewing the changes of this session
    private readonly Action? _exportProfile;
    private readonly ObservableCollection<DiffRowItem> _rows = [];

    public ReviewDiffWindow(MainViewModel vm, Action exportProfile)
    {
        InitializeComponent();
        _vm = vm;
        _exportProfile = exportProfile;

        Title = HeaderTitle.Text = "Review changes";
        StatusColumn.Visibility = Visibility.Collapsed;
        LeftValueColumn.Header = "Old value";
        RightValueColumn.Header = "New value";
        ApplyAllBtn.Visibility = Visibility.Collapsed;

        LoadSessionChanges();
        DiffGrid.ItemsSource = _rows;
    }

    public ReviewDiffWindow(MainViewModel vm, string otherFilePath, IReadOnlyList<NvramDiffEntry> diffs)
    {
        InitializeComponent();
        _vm = vm;
        _compareFileName = Path.GetFileName(otherFilePath);

        Title = HeaderTitle.Text = $"Compare with {_compareFileName}";
        LeftValueColumn.Header = "This document";
        RightValueColumn.Header = "Other file";
        ExportProfileBtn.Visibility = Visibility.Collapsed;
        FooterHint.Text = "Using a value changes the open document. The BIOS is not written.";

        foreach (var d in diffs)
        {
            _rows.Add(new DiffRowItem
            {
                StatusText = d.Status switch
                {
                    NvramDiffStatus.OnlyInCurrent => "Only in this document",
                    NvramDiffStatus.OnlyInOther => "Only in other file",
                    _ => "Different"
                },
                SetupQuestion = d.SetupQuestion,
                Token = d.Token,
                Offset = d.Offset,
                LeftValue = d.CurrentValue,
                RightValue = d.OtherValue,
                ActionLabel = "Use value",
                CanExecuteAction = d.CanApplyFromOther,
                CompareEntry = d
            });
        }

        UpdateCompareState(string.Empty);
        DiffGrid.ItemsSource = _rows;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Ui.ApplyDarkTitleBar(this);
    }

    private void LoadSessionChanges()
    {
        _rows.Clear();
        foreach (var q in _vm.GetModifiedQuestions())
        {
            _rows.Add(new DiffRowItem
            {
                StatusText = "Changed",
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
            ? "No unsaved changes."
            : $"Unsaved changes in {_vm.FileNameDisplay}: {_rows.Count:N0}";
        ExportProfileBtn.IsEnabled = _rows.Count > 0;
    }

    private void UpdateCompareState(string prefix)
    {
        var usable = _rows.Count(r => r.CanExecuteAction);
        HeaderSubtitle.Text = $"{prefix}Differences: {_rows.Count:N0}. Values you can use: {usable:N0}.";
        ApplyAllBtn.IsEnabled = usable > 0;
    }

    private void RowAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DiffRowItem row }) return;

        if (row.SessionQuestion is not null)
        {
            row.SessionQuestion.Revert();
            LoadSessionChanges();
        }
        else
        {
            UseOtherValues([row], $"Use '{row.SetupQuestion}' from {_compareFileName}");
        }
    }

    private void ApplyAll_Click(object sender, RoutedEventArgs e)
    {
        var usable = _rows.Where(r => r.CanExecuteAction).ToList();
        UseOtherValues(usable, $"Use {usable.Count:N0} value(s) from {_compareFileName}");
    }

    /// <summary>One undo step. A row whose value could not be set stays in the list and says so.</summary>
    private void UseOtherValues(IReadOnlyList<DiffRowItem> rows, string description)
    {
        var used = new HashSet<DiffRowItem>(ReferenceEqualityComparer.Instance);
        _vm.ExecuteBatchModelMutation(description, () =>
        {
            foreach (var row in rows)
            {
                if (row.CompareEntry is { CurrentQuestion: { } target, OtherQuestion: { } source }
                    && NvramComparer.TryApplyValueFrom(target, source))
                    used.Add(row);
            }
        });

        // By index: records compare by value, so Remove could hit another row with the same content.
        for (var i = _rows.Count - 1; i >= 0; i--)
        {
            var row = _rows[i];
            if (used.Contains(row))
                _rows.RemoveAt(i);
            else if (rows.Any(r => ReferenceEquals(r, row)))
                _rows[i] = row with { StatusText = "Not used: this document has no such option", Failed = true, CanExecuteAction = false };
        }

        var failed = rows.Count - used.Count;
        var summary = $"Values used: {used.Count:N0}. " + (failed > 0 ? $"Not possible: {failed:N0}. " : string.Empty);
        UpdateCompareState(summary);
        _vm.StatusMessage = $"{summary}Source: {_compareFileName}.";
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e) => _exportProfile?.Invoke();

    private void CopySummary_Click(object sender, RoutedEventArgs e)
    {
        if (_compareFileName is null)
        {
            Copy(_vm.BuildDiffSummary());
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"{_vm.FileNameDisplay} compared with {_compareFileName}: {_rows.Count} differences");
        sb.AppendLine(new string('-', 60));
        foreach (var r in _rows)
        {
            sb.AppendLine($"[{r.StatusText}] {r.SetupQuestion} [Token={r.Token}, Offset={r.Offset}]");
            sb.AppendLine($"  This document: {r.LeftValue}");
            sb.AppendLine($"  Other file:    {r.RightValue}");
        }
        Copy(sb.ToString());
    }

    private void Copy(string text)
    {
        Ui.Copy(_vm, text, "the summary");
        FooterHint.Text = _vm.StatusMessage; // the main status bar is behind this window
    }
}
