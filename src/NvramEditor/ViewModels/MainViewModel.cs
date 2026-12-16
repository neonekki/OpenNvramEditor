using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Data;
using NvramEditor.Core;

namespace NvramEditor.ViewModels;

public enum QuestionFilterMode
{
    All,
    Modified,
    NonDefault,
    Pinned,
    Duplicates,
    OptionsOnly,
    ValuesOnly
}

public sealed record QuestionEditChange(
    QuestionItemViewModel Question,
    QuestionStateSnapshot Before,
    QuestionStateSnapshot After);

public sealed record EditTransaction(string Description, IReadOnlyList<QuestionEditChange> Changes);

public sealed class MainViewModel : INotifyPropertyChanged
{
    private NvramDocument? _document;
    private QuestionItemViewModel? _selectedQuestion;
    private string _searchText = string.Empty;
    private QuestionFilterMode _filterMode = QuestionFilterMode.All;
    private string _statusMessage = "Click 'Read from BIOS' to load your current BIOS settings, or drop an nvram.txt file here.";
    private bool _isBusy;
    private string? _scewinPath;
    private int _filteredCount;

    private readonly HashSet<string> _pinnedKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<EditTransaction> _undoStack = new();
    private readonly Stack<EditTransaction> _redoStack = new();

    public MainViewModel()
    {
        QuestionsView = CollectionViewSource.GetDefaultView(AllQuestions);
        QuestionsView.Filter = FilterPredicate;

        var settings = ScewinRunner.LoadSettings();
        foreach (var key in settings.PinnedKeys)
            _pinnedKeys.Add(key);
        foreach (var recent in settings.RecentFiles.Where(File.Exists))
            RecentFiles.Add(recent);

        _scewinPath = ScewinRunner.FindScewinExecutable();
    }

    public NvramDocument? Document => _document;
    public ObservableCollection<QuestionItemViewModel> AllQuestions { get; } = [];
    public ObservableCollection<string> RecentFiles { get; } = [];
    public ICollectionView QuestionsView { get; }

    public bool HasDocument => _document is not null;
    public bool CanInteract => !IsBusy;
    public bool CanEditDocument => HasDocument && !IsBusy;
    public bool HasModified => ModifiedCount > 0;
    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);
    public bool IsScewinFound => !string.IsNullOrWhiteSpace(_scewinPath) && File.Exists(_scewinPath);
    public bool HasAmiDriver => ScewinRunner.HasAmiDriver(_scewinPath);
    public bool CanUndo => _undoStack.Count > 0 && CanEditDocument;
    public bool CanRedo => _redoStack.Count > 0 && CanEditDocument;
    public bool HasRecentFiles => RecentFiles.Count > 0;

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value) return;
            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanInteract));
            OnPropertyChanged(nameof(CanEditDocument));
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
        }
    }

    public string? ScewinPath
    {
        get => _scewinPath;
        set
        {
            if (string.Equals(_scewinPath, value, StringComparison.Ordinal)) return;
            _scewinPath = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ScewinStatusText));
            OnPropertyChanged(nameof(ScewinTooltip));
            OnPropertyChanged(nameof(IsScewinFound));
            OnPropertyChanged(nameof(HasAmiDriver));
        }
    }

    public string ScewinStatusText => IsScewinFound
        ? (HasAmiDriver ? Path.GetFileName(_scewinPath!) : $"{Path.GetFileName(_scewinPath!)} (no driver)")
        : "Locate SCEWIN";

    public string ScewinTooltip
    {
        get
        {
            if (!IsScewinFound)
                return "SCEWIN_64.exe not found. Click to locate it.";
            var drvNote = HasAmiDriver
                ? "amifldrv driver detected."
                : "Warning: amifldrv64.sys not found in the same folder.";
            return $"{_scewinPath}\n{drvNote}\nClick to change.";
        }
    }

    public string FileNameDisplay => _document?.FilePath is { Length: > 0 } p
        ? Path.GetFileName(p)
        : "No file loaded";

    public string FilePathDisplay => _document?.FilePath ?? string.Empty;
    public string HiiCrc32Display => _document?.HiiCrc32 ?? string.Empty;
    public bool HasHiiCrc32 => !string.IsNullOrWhiteSpace(_document?.HiiCrc32);
    public string FileFormatDisplay => _document is null
        ? string.Empty
        : $"{_document.EncodingDisplayName} · {(_document.LineEnding == "\r\n" ? "CRLF" : "LF")}";

    public int TotalCount => AllQuestions.Count;
    public int FilteredCount => _filteredCount;
    public int ModifiedCount => AllQuestions.Count(q => q.IsModified);
    public int NonDefaultCount => AllQuestions.Count(q => q.IsDifferentFromBiosDefault);
    public int PinnedCount => AllQuestions.Count(q => q.IsPinned);
    public int DuplicateCount => AllQuestions.Count(q => q.HasDuplicateName);

    public QuestionItemViewModel? SelectedQuestion
    {
        get => _selectedQuestion;
        set
        {
            if (ReferenceEquals(_selectedQuestion, value)) return;
            _selectedQuestion = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedQuestion));
        }
    }

    public bool HasSelectedQuestion => SelectedQuestion is not null;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (string.Equals(_searchText, value, StringComparison.Ordinal)) return;
            _searchText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSearchText));
            RefreshFilter();
        }
    }

    public QuestionFilterMode FilterMode
    {
        get => _filterMode;
        set
        {
            if (_filterMode == value) return;
            _filterMode = value;
            OnPropertyChanged();
            RefreshFilter();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (string.Equals(_statusMessage, value, StringComparison.Ordinal)) return;
            _statusMessage = value;
            OnPropertyChanged();
        }
    }

    public void LoadFile(string path, string? preserveSelectionKey = null)
    {
        var doc = ScewinParser.ParseFile(path);
        _document = doc;
        _undoStack.Clear();
        _redoStack.Clear();

        AllQuestions.Clear();
        foreach (var q in doc.Questions)
        {
            var pinned = _pinnedKeys.Contains(q.UniqueKey);
            AllQuestions.Add(new QuestionItemViewModel(q, doc, pinned, OnQuestionEditCommitted, OnQuestionPinToggled));
        }

        if (!string.IsNullOrEmpty(preserveSelectionKey))
        {
            SelectedQuestion = AllQuestions.FirstOrDefault(q =>
                                   string.Equals(q.UniqueKey, preserveSelectionKey, StringComparison.OrdinalIgnoreCase))
                               ?? AllQuestions.FirstOrDefault();
        }
        else
        {
            SelectedQuestion = AllQuestions.FirstOrDefault();
        }

        RefreshFilter();
        RecordRecentFile(path);

        OnPropertyChanged(nameof(HasDocument));
        OnPropertyChanged(nameof(CanEditDocument));
        OnPropertyChanged(nameof(FileNameDisplay));
        OnPropertyChanged(nameof(FilePathDisplay));
        OnPropertyChanged(nameof(HiiCrc32Display));
        OnPropertyChanged(nameof(HasHiiCrc32));
        OnPropertyChanged(nameof(FileFormatDisplay));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(DuplicateCount));
        OnPropertyChanged(nameof(PinnedCount));
        OnPropertyChanged(nameof(NonDefaultCount));
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(HasModified));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));

        StatusMessage = $"Loaded {TotalCount:N0} settings from {FileNameDisplay}.";
    }

    public void SaveTo(string path)
    {
        if (_document is null) return;
        var savedCount = ModifiedCount;
        var currentSelectedKey = SelectedQuestion?.UniqueKey;
        ScewinWriter.SaveFile(_document, path);
        // Reload from saved file so Original values match saved state cleanly, preserving selected item
        LoadFile(path, preserveSelectionKey: currentSelectedKey);
        StatusMessage = $"Saved {savedCount} change(s) to {FileNameDisplay}.";
    }

    public string? GetCurrentFilePath() => _document?.FilePath;

    public IReadOnlyList<QuestionItemViewModel> GetModifiedQuestions() =>
        AllQuestions.Where(q => q.IsModified).ToList();

    public void RevertAll()
    {
        var modified = AllQuestions.Where(q => q.IsModified).ToList();
        if (modified.Count == 0) return;

        var changes = new List<QuestionEditChange>(modified.Count);
        foreach (var q in modified)
        {
            var before = q.CaptureSnapshot();
            q.Model.RevertToOriginal();
            q.SyncFromModel();
            var after = q.CaptureSnapshot();
            if (before != after)
                changes.Add(new QuestionEditChange(q, before, after));
        }

        if (changes.Count > 0)
        {
            PushTransaction(new EditTransaction($"Revert {changes.Count} setting(s)", changes));
        }

        NotifyCountsChanged();
        RefreshFilter();
        StatusMessage = $"Reverted {changes.Count} unsaved change(s).";
    }

    public void Undo()
    {
        if (_undoStack.Count == 0) return;
        var tx = _undoStack.Pop();
        foreach (var change in tx.Changes)
        {
            change.Question.ApplySnapshotSilently(change.Before);
        }
        _redoStack.Push(tx);

        NotifyCountsChanged();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        if (FilterMode is QuestionFilterMode.Modified or QuestionFilterMode.NonDefault)
            RefreshFilter();

        StatusMessage = $"Undid: {tx.Description}";
    }

    public void Redo()
    {
        if (_redoStack.Count == 0) return;
        var tx = _redoStack.Pop();
        foreach (var change in tx.Changes)
        {
            change.Question.ApplySnapshotSilently(change.After);
        }
        _undoStack.Push(tx);

        NotifyCountsChanged();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        if (FilterMode is QuestionFilterMode.Modified or QuestionFilterMode.NonDefault)
            RefreshFilter();

        StatusMessage = $"Redid: {tx.Description}";
    }

    public void ExecuteBatchModelMutation(string description, Action mutation)
    {
        var beforeSnapshots = AllQuestions.ToDictionary(q => q, q => q.CaptureSnapshot());
        mutation();

        var changes = new List<QuestionEditChange>();
        foreach (var q in AllQuestions)
        {
            var after = q.CaptureSnapshot();
            if (beforeSnapshots[q] != after)
            {
                q.SyncFromModel();
                changes.Add(new QuestionEditChange(q, beforeSnapshots[q], after));
            }
        }

        if (changes.Count > 0)
        {
            PushTransaction(new EditTransaction(description, changes));
            NotifyCountsChanged();
            RefreshFilter();
        }
    }

    public string BuildDiffSummary()
    {
        var modified = AllQuestions.Where(q => q.IsModified).ToList();
        if (modified.Count == 0)
            return "No modified settings.";

        var sb = new StringBuilder();
        sb.AppendLine($"OpenNVRAM Editor Change Summary ({modified.Count} modified)");
        sb.AppendLine($"Source: {_document?.FilePath ?? "Unknown"}");
        if (HasHiiCrc32)
            sb.AppendLine($"HIICrc32: {HiiCrc32Display}");
        sb.AppendLine(new string('-', 60));
        foreach (var q in modified)
        {
            sb.AppendLine($"{q.SetupQuestion} [Token={q.Token}, Offset={q.Offset}]");
            sb.AppendLine($"  Old: {q.OriginalDisplayValue}");
            sb.AppendLine($"  New: {q.CurrentDisplayValue}");
        }
        return sb.ToString();
    }

    public void RefreshFilter()
    {
        QuestionsView.Refresh();
        var count = 0;
        foreach (var _ in QuestionsView) count++;
        _filteredCount = count;
        OnPropertyChanged(nameof(FilteredCount));
    }

    private void OnQuestionEditCommitted(
        QuestionItemViewModel question,
        QuestionStateSnapshot before,
        QuestionStateSnapshot after,
        string description)
    {
        PushTransaction(new EditTransaction(description, [new QuestionEditChange(question, before, after)]));
        NotifyCountsChanged();
        if (FilterMode is QuestionFilterMode.Modified or QuestionFilterMode.NonDefault)
            RefreshFilter();
    }

    private void OnQuestionPinToggled(QuestionItemViewModel question)
    {
        if (question.IsPinned)
            _pinnedKeys.Add(question.UniqueKey);
        else
            _pinnedKeys.Remove(question.UniqueKey);

        ScewinRunner.SavePinnedKeys(_pinnedKeys);
        OnPropertyChanged(nameof(PinnedCount));
        if (FilterMode == QuestionFilterMode.Pinned)
            RefreshFilter();
    }

    private void PushTransaction(EditTransaction tx)
    {
        _undoStack.Push(tx);
        _redoStack.Clear();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    private void NotifyCountsChanged()
    {
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(HasModified));
        OnPropertyChanged(nameof(NonDefaultCount));
    }

    private void RecordRecentFile(string path)
    {
        ScewinRunner.AddRecentFile(path);
        var existing = RecentFiles.FirstOrDefault(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            RecentFiles.Remove(existing);
        RecentFiles.Insert(0, path);
        while (RecentFiles.Count > 10)
            RecentFiles.RemoveAt(RecentFiles.Count - 1);
        OnPropertyChanged(nameof(HasRecentFiles));
    }

    private bool FilterPredicate(object obj)
    {
        if (obj is not QuestionItemViewModel q) return false;

        var modeMatch = FilterMode switch
        {
            QuestionFilterMode.All => true,
            QuestionFilterMode.Modified => q.IsModified,
            QuestionFilterMode.NonDefault => q.IsDifferentFromBiosDefault,
            QuestionFilterMode.Pinned => q.IsPinned,
            QuestionFilterMode.Duplicates => q.HasDuplicateName,
            QuestionFilterMode.OptionsOnly => q.IsOptionsKind,
            QuestionFilterMode.ValuesOnly => q.IsValueKind,
            _ => true
        };

        return modeMatch && q.MatchesSearch(SearchText);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
