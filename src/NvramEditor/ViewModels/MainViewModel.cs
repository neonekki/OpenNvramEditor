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

    // The typing burst in progress: its question, the value it started from, and its undo step.
    private QuestionItemViewModel? _burstQuestion;
    private QuestionStateSnapshot? _burstBefore;
    private EditTransaction? _burstStep;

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
            Notify(nameof(IsBusy), nameof(CanInteract), nameof(CanEditDocument), nameof(CanUndo), nameof(CanRedo));
        }
    }

    public string? ScewinPath
    {
        get => _scewinPath;
        set
        {
            if (string.Equals(_scewinPath, value, StringComparison.Ordinal)) return;
            _scewinPath = value;
            Notify(nameof(ScewinPath), nameof(ScewinStatusText), nameof(ScewinTooltip), nameof(IsScewinFound), nameof(HasAmiDriver));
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
    public int ModifiedCount { get; private set; }
    public int NonDefaultCount { get; private set; }
    public int PinnedCount { get; private set; }
    public int DuplicateCount { get; private set; }
    public int InvalidCount { get; private set; }
    public bool HasInvalid => InvalidCount > 0;
    public bool HasNoMatches => HasDocument && FilteredCount == 0;

    public bool IsLiveExtract => _document?.FilePath is { Length: > 0 } path
        && Path.GetFullPath(path).StartsWith(
            Path.GetFullPath(ScewinRunner.ExtractsDir) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    public QuestionItemViewModel? SelectedQuestion
    {
        get => _selectedQuestion;
        set
        {
            if (ReferenceEquals(_selectedQuestion, value)) return;
            EndEditBurst();
            _selectedQuestion = value;
            Notify(nameof(SelectedQuestion), nameof(HasSelectedQuestion));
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
            Notify(nameof(SearchText), nameof(HasSearchText));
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
        // Parse and check before touching any state, so a failed load keeps the current document.
        var doc = ScewinParser.ParseFile(path);
        if (doc.Questions.Count == 0)
            throw new InvalidDataException($"{Path.GetFileName(path)} has no SCEWIN settings.");

        EndEditBurst();
        _document = doc;
        _undoStack.Clear();
        _redoStack.Clear();

        AllQuestions.Clear();
        foreach (var q in doc.Questions)
        {
            var pinned = _pinnedKeys.Contains(q.UniqueKey);
            AllQuestions.Add(new QuestionItemViewModel(q, doc, pinned, OnQuestionEditCommitted, OnQuestionPinToggled));
        }

        SelectedQuestion = AllQuestions.FirstOrDefault(q =>
                               string.Equals(q.UniqueKey, preserveSelectionKey, StringComparison.OrdinalIgnoreCase))
                           ?? AllQuestions.FirstOrDefault();

        UpdateCounts();
        RefreshFilter();
        RecordRecentFile(path);
        NotifyDocumentChanged();
        Notify(nameof(HasDocument), nameof(CanEditDocument), nameof(HiiCrc32Display), nameof(HasHiiCrc32),
            nameof(TotalCount), nameof(CanUndo), nameof(CanRedo), nameof(HasNoMatches));

        StatusMessage = $"Loaded {TotalCount:N0} settings from {FileNameDisplay}.";
    }

    public void SaveTo(string path)
    {
        if (_document is null) return;
        EndEditBurst();
        var savedCount = ModifiedCount;
        var selected = SelectedQuestion;

        ScewinWriter.SaveFile(_document, path);
        _document.AcceptChanges();
        _document.FilePath = path;

        foreach (var q in AllQuestions) q.SyncFromModel();
        UpdateCounts();
        RefreshFilter();
        SelectedQuestion = selected;
        RecordRecentFile(path);
        NotifyDocumentChanged();

        StatusMessage = $"Saved {savedCount} change(s) to {FileNameDisplay}.";
    }

    private void NotifyDocumentChanged() =>
        Notify(nameof(FileNameDisplay), nameof(FilePathDisplay), nameof(FileFormatDisplay), nameof(IsLiveExtract));

    public string? GetCurrentFilePath() => _document?.FilePath;

    public IReadOnlyList<QuestionItemViewModel> GetModifiedQuestions() =>
        AllQuestions.Where(q => q.IsModified).ToList();

    public IReadOnlyList<QuestionItemViewModel> GetInvalidQuestions() =>
        AllQuestions.Where(q => !q.Model.IsValid).ToList();

    public void RevertAll()
    {
        if (IsBusy) return;
        var modified = GetModifiedQuestions();
        if (modified.Count == 0) return;

        ExecuteBatchModelMutation($"Revert {modified.Count} setting(s)", () =>
        {
            foreach (var q in modified) q.Model.RevertToOriginal();
        });
        StatusMessage = $"Reverted {modified.Count} unsaved change(s).";
    }

    public void Undo() => Step(_undoStack, _redoStack, change => change.Before, "Undid");

    public void Redo() => Step(_redoStack, _undoStack, change => change.After, "Redid");

    private void Step(
        Stack<EditTransaction> from,
        Stack<EditTransaction> to,
        Func<QuestionEditChange, QuestionStateSnapshot> target,
        string verb)
    {
        if (IsBusy) return;
        EndEditBurst();
        if (!from.TryPop(out var tx)) return;

        foreach (var change in tx.Changes)
            change.Question.ApplySnapshotSilently(target(change));
        to.Push(tx);

        AfterEdit();
        Notify(nameof(CanUndo), nameof(CanRedo));
        if (tx.Changes is [var only] && QuestionsView.Contains(only.Question))
            SelectedQuestion = only.Question;

        StatusMessage = $"{verb}: {tx.Description}";
    }

    public void EndEditBurst()
    {
        _burstQuestion = null;
        _burstBefore = null;
        _burstStep = null;
    }

    public void ExecuteBatchModelMutation(string description, Action mutation)
    {
        EndEditBurst();
        var before = AllQuestions.Select(q => q.CaptureSnapshot()).ToList();
        mutation();

        var changes = new List<QuestionEditChange>();
        for (var i = 0; i < AllQuestions.Count; i++)
        {
            var q = AllQuestions[i];
            var after = q.CaptureSnapshot();
            if (before[i] == after) continue;
            q.SyncFromModel();
            changes.Add(new QuestionEditChange(q, before[i], after));
        }

        if (changes.Count == 0) return;
        PushTransaction(new EditTransaction(description, changes));
        UpdateCounts();
        RefreshFilter();
    }

    public string BuildDiffSummary()
    {
        var modified = GetModifiedQuestions();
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
        Notify(nameof(FilteredCount), nameof(HasNoMatches));
    }

    private void OnQuestionEditCommitted(
        QuestionItemViewModel question,
        QuestionStateSnapshot before,
        QuestionStateSnapshot after,
        string description,
        bool typing)
    {
        if (!typing)
        {
            EndEditBurst();
        }
        else if (ReferenceEquals(_burstQuestion, question))
        {
            // Replace the burst's step, keeping the value the burst started from.
            before = _burstBefore!;
            if (_burstStep is not null) _undoStack.Pop();
        }
        else
        {
            EndEditBurst();
            _burstQuestion = question;
            _burstBefore = before;
        }

        var step = before == after ? null : new EditTransaction(description, [new QuestionEditChange(question, before, after)]);
        if (typing) _burstStep = step;
        if (step is not null) PushTransaction(step);
        else Notify(nameof(CanUndo));

        AfterEdit();
    }

    private void AfterEdit()
    {
        UpdateCounts();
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
        UpdateCounts();
        if (FilterMode == QuestionFilterMode.Pinned)
            RefreshFilter();
    }

    private void PushTransaction(EditTransaction tx)
    {
        _undoStack.Push(tx);
        _redoStack.Clear();
        Notify(nameof(CanUndo), nameof(CanRedo));
    }

    private void UpdateCounts()
    {
        int modified = 0, nonDefault = 0, pinned = 0, duplicate = 0, invalid = 0;
        foreach (var q in AllQuestions)
        {
            if (q.IsModified) modified++;
            if (q.IsDifferentFromBiosDefault) nonDefault++;
            if (q.IsPinned) pinned++;
            if (q.HasDuplicateName) duplicate++;
            if (!q.Model.IsValid) invalid++;
        }

        (ModifiedCount, NonDefaultCount, PinnedCount, DuplicateCount, InvalidCount) =
            (modified, nonDefault, pinned, duplicate, invalid);
        Notify(nameof(ModifiedCount), nameof(HasModified), nameof(NonDefaultCount), nameof(PinnedCount),
            nameof(DuplicateCount), nameof(InvalidCount), nameof(HasInvalid));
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

    private void Notify(params ReadOnlySpan<string> names)
    {
        foreach (var name in names) OnPropertyChanged(name);
    }
}
