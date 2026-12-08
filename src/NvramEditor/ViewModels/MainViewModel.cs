using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Data;
using NvramEditor.Core;

namespace NvramEditor.ViewModels;

public enum QuestionFilterMode
{
    All,
    Modified,
    Duplicates,
    OptionsOnly,
    ValuesOnly
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private NvramDocument? _document;
    private QuestionItemViewModel? _selectedQuestion;
    private string _searchText = string.Empty;
    private QuestionFilterMode _filterMode = QuestionFilterMode.All;
    private string _statusMessage = "Click 'Read from BIOS' to load your current BIOS settings, or drop an nvram.txt file here.";
    private bool _isBusy;
    private string? _scewinPath;

    public MainViewModel()
    {
        QuestionsView = CollectionViewSource.GetDefaultView(AllQuestions);
        QuestionsView.Filter = FilterPredicate;
        _scewinPath = ScewinRunner.FindScewinExecutable();
    }

    public ObservableCollection<QuestionItemViewModel> AllQuestions { get; } = [];
    public ICollectionView QuestionsView { get; }

    public bool HasDocument => _document is not null;
    public bool CanInteract => !IsBusy;
    public bool CanEditDocument => HasDocument && !IsBusy;
    public bool HasModified => ModifiedCount > 0;
    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);
    public bool IsScewinFound => !string.IsNullOrWhiteSpace(_scewinPath) && System.IO.File.Exists(_scewinPath);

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
            OnPropertyChanged(nameof(IsScewinFound));
        }
    }

    public string ScewinStatusText => IsScewinFound
        ? System.IO.Path.GetFileName(_scewinPath!)
        : "Locate SCEWIN";
    public string FileNameDisplay => _document?.FilePath is { Length: > 0 } p
        ? System.IO.Path.GetFileName(p)
        : "No file loaded";

    public string FilePathDisplay => _document?.FilePath ?? string.Empty;

    public int TotalCount => AllQuestions.Count;
    public int FilteredCount => QuestionsView.Cast<object>().Count();
    public int ModifiedCount => AllQuestions.Count(q => q.IsModified);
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

    public void LoadFile(string path)
    {
        var doc = ScewinParser.ParseFile(path);
        _document = doc;

        AllQuestions.Clear();
        foreach (var q in doc.Questions)
        {
            AllQuestions.Add(new QuestionItemViewModel(q, doc, OnAnyQuestionChanged));
        }

        SelectedQuestion = AllQuestions.FirstOrDefault();
        RefreshFilter();

        OnPropertyChanged(nameof(HasDocument));
        OnPropertyChanged(nameof(CanEditDocument));
        OnPropertyChanged(nameof(FileNameDisplay));
        OnPropertyChanged(nameof(FilePathDisplay));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(DuplicateCount));
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(HasModified));

        StatusMessage = $"Loaded {TotalCount:N0} settings from {FileNameDisplay}.";
    }

    public void SaveTo(string path)
    {
        if (_document is null) return;
        ScewinWriter.SaveFile(_document, path);
        var savedCount = ModifiedCount;
        // Reload from saved file so Original values now match saved state cleanly
        LoadFile(path);
        StatusMessage = $"Saved {savedCount} change(s) to {FileNameDisplay}.";
    }

    public string? GetCurrentFilePath() => _document?.FilePath;

    public void RevertAll()
    {
        foreach (var q in AllQuestions)
        {
            if (q.IsModified)
                q.Revert();
        }
        RefreshFilter();
        StatusMessage = "Reverted all unsaved changes.";
    }

    public string BuildDiffSummary()
    {
        var modified = AllQuestions.Where(q => q.IsModified).ToList();
        if (modified.Count == 0)
            return "No modified settings.";

        var sb = new StringBuilder();
        sb.AppendLine($"OpenNVRAM Editor Change Summary ({modified.Count} modified)");
        sb.AppendLine($"Source: {_document?.FilePath ?? "Unknown"}");
        sb.AppendLine(new string('-', 60));
        foreach (var q in modified)
        {
            sb.AppendLine($"{q.SetupQuestion} [Token={q.Token}, Offset={q.Offset}]");
            sb.AppendLine($"  Old: {q.OriginalDisplayValue}");
            sb.AppendLine($"  New: {q.CurrentDisplayValue}");
        }
        return sb.ToString();
    }

    private void OnAnyQuestionChanged()
    {
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(HasModified));
        if (FilterMode == QuestionFilterMode.Modified)
            RefreshFilter();
    }

    private void RefreshFilter()
    {
        QuestionsView.Refresh();
        OnPropertyChanged(nameof(FilteredCount));
    }

    private bool FilterPredicate(object obj)
    {
        if (obj is not QuestionItemViewModel q) return false;

        var modeMatch = FilterMode switch
        {
            QuestionFilterMode.All => true,
            QuestionFilterMode.Modified => q.IsModified,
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
