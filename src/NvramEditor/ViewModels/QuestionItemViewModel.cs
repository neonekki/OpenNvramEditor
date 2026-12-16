using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using NvramEditor.Core;

namespace NvramEditor.ViewModels;

public sealed record QuestionStateSnapshot(string? SelectedOptionCode, string Value);

public sealed class OptionItemViewModel : INotifyPropertyChanged
{
    private readonly NvramOption _model;
    private readonly Action<OptionItemViewModel> _onSelected;

    public OptionItemViewModel(NvramOption model, string groupName, Action<OptionItemViewModel> onSelected)
    {
        _model = model;
        GroupName = groupName;
        _onSelected = onSelected;
    }

    public NvramOption Model => _model;
    public string GroupName { get; }
    public string Code => _model.Code;
    public string Label => _model.Label;
    public string DisplayText => _model.DisplayText;
    public bool IsOriginal => _model.OriginalIsSelected;

    public bool IsSelected
    {
        get => _model.IsSelected;
        set
        {
            if (_model.IsSelected == value) return;
            if (value)
            {
                _onSelected(this);
            }
            else
            {
                _model.IsSelected = false;
                OnPropertyChanged();
            }
        }
    }

    public void SyncFromModel()
    {
        OnPropertyChanged(nameof(IsSelected));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class QuestionItemViewModel : INotifyPropertyChanged
{
    private readonly NvramQuestion _model;
    private readonly NvramDocument _doc;
    private readonly Action<QuestionItemViewModel, QuestionStateSnapshot, QuestionStateSnapshot, string> _onEditCommitted;
    private readonly Action<QuestionItemViewModel> _onPinToggled;
    private bool _isPinned;
    private bool _suppressEditRecording;

    public QuestionItemViewModel(
        NvramQuestion model,
        NvramDocument doc,
        bool isPinned,
        Action<QuestionItemViewModel, QuestionStateSnapshot, QuestionStateSnapshot, string> onEditCommitted,
        Action<QuestionItemViewModel> onPinToggled)
    {
        _model = model;
        _doc = doc;
        _isPinned = isPinned;
        _onEditCommitted = onEditCommitted;
        _onPinToggled = onPinToggled;

        var groupName = $"OptGrp_{model.Index}";
        Options = new ObservableCollection<OptionItemViewModel>(
            model.Options.Select(o => new OptionItemViewModel(o, groupName, OnOptionSelected)));
    }

    public NvramQuestion Model => _model;
    public string UniqueKey => _model.UniqueKey;
    public string SetupQuestion => string.IsNullOrWhiteSpace(_model.SetupQuestion) ? "(Unnamed Setting)" : _model.SetupQuestion;
    public string HelpString => string.IsNullOrWhiteSpace(_model.HelpString) ? "No help string provided in nvram.txt." : _model.HelpString;
    public string Token => _model.Token;
    public string Offset => _model.Offset;
    public string Width => _model.Width;
    public string MapString => _model.MapString;
    public bool HasMapString => !string.IsNullOrWhiteSpace(_model.MapString);
    public string BiosDefault => string.IsNullOrWhiteSpace(_model.BiosDefault) ? "-" : _model.BiosDefault;
    public string LineRange => $"L{_model.StartLineIndex + 1}–L{_model.EndLineIndex + 1}";
    public NvramQuestionKind Kind => _model.Kind;
    public bool IsOptionsKind => _model.Kind == NvramQuestionKind.Options;
    public bool IsValueKind => _model.Kind == NvramQuestionKind.NumericOrValue;
    public bool IsReadOnlyKind => _model.Kind == NvramQuestionKind.ReadOnlyOrUnknown;
    public bool HasDuplicateName => _model.HasDuplicateName;
    public bool IsModified => _model.IsModified;
    public bool IsDifferentFromBiosDefault => _model.IsDifferentFromBiosDefault;
    public bool HasValidBiosDefault => _model.HasValidBiosDefault;
    public bool CanResetToBiosDefault => _model.HasValidBiosDefault && _model.IsDifferentFromBiosDefault;
    public string CurrentDisplayValue => _model.CurrentDisplayValue;
    public string OriginalDisplayValue => _model.OriginalDisplayValue;

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned == value) return;
            _isPinned = value;
            OnPropertyChanged();
            _onPinToggled(this);
        }
    }

    public ObservableCollection<OptionItemViewModel> Options { get; }

    public string EditableValue
    {
        get => _model.CurrentValue;
        set
        {
            if (string.Equals(_model.CurrentValue, value, StringComparison.Ordinal)) return;
            var before = CaptureSnapshot();
            _model.CurrentValue = value;
            var after = CaptureSnapshot();
            NotifyAllStateChanged();
            if (!_suppressEditRecording)
            {
                _onEditCommitted(this, before, after, $"Edit '{SetupQuestion}'");
            }
        }
    }

    public string? ValueSummaryText => _model.ValidateCurrentValue().SummaryText;
    public string? ValueWarningText => _model.ValidateCurrentValue().WarningText;
    public bool HasValueSummary => !string.IsNullOrWhiteSpace(ValueSummaryText);
    public bool HasValueWarning => !string.IsNullOrWhiteSpace(ValueWarningText);

    public string RawPreview => ScewinWriter.FormatQuestionPreview(_doc, _model);

    public QuestionStateSnapshot CaptureSnapshot()
    {
        var selectedCode = _model.Options.FirstOrDefault(o => o.IsSelected)?.Code;
        return new QuestionStateSnapshot(selectedCode, _model.CurrentValue);
    }

    public void ApplySnapshotSilently(QuestionStateSnapshot snapshot)
    {
        _suppressEditRecording = true;
        try
        {
            if (_model.Kind == NvramQuestionKind.Options)
            {
                foreach (var opt in _model.Options)
                {
                    opt.IsSelected = snapshot.SelectedOptionCode is not null &&
                                     string.Equals(opt.Code, snapshot.SelectedOptionCode, StringComparison.OrdinalIgnoreCase);
                }
            }
            else if (_model.Kind == NvramQuestionKind.NumericOrValue)
            {
                _model.CurrentValue = snapshot.Value;
            }

            SyncFromModel();
        }
        finally
        {
            _suppressEditRecording = false;
        }
    }

    public void SyncFromModel()
    {
        foreach (var opt in Options) opt.SyncFromModel();
        OnPropertyChanged(nameof(EditableValue));
        NotifyAllStateChanged();
    }

    private void OnOptionSelected(OptionItemViewModel selected)
    {
        var before = CaptureSnapshot();
        foreach (var opt in Options)
        {
            var shouldSelect = ReferenceEquals(opt, selected);
            if (opt.Model.IsSelected != shouldSelect)
            {
                opt.Model.IsSelected = shouldSelect;
                opt.SyncFromModel();
            }
        }
        var after = CaptureSnapshot();
        NotifyAllStateChanged();
        if (!_suppressEditRecording && before != after)
        {
            _onEditCommitted(this, before, after, $"Change '{SetupQuestion}'");
        }
    }

    public void Revert()
    {
        if (!IsModified) return;
        var before = CaptureSnapshot();
        _model.RevertToOriginal();
        var after = CaptureSnapshot();
        SyncFromModel();
        if (!_suppressEditRecording && before != after)
        {
            _onEditCommitted(this, before, after, $"Revert '{SetupQuestion}'");
        }
    }

    public bool ResetToBiosDefault()
    {
        var before = CaptureSnapshot();
        if (!_model.TryResetToBiosDefault())
            return false;
        var after = CaptureSnapshot();
        SyncFromModel();
        if (!_suppressEditRecording && before != after)
        {
            _onEditCommitted(this, before, after, $"Reset '{SetupQuestion}' to BIOS Default");
        }
        return true;
    }

    public bool MatchesSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;

        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var term in terms)
        {
            var matched = SetupQuestion.Contains(term, StringComparison.OrdinalIgnoreCase)
                || Token.Contains(term, StringComparison.OrdinalIgnoreCase)
                || Offset.Contains(term, StringComparison.OrdinalIgnoreCase)
                || HelpString.Contains(term, StringComparison.OrdinalIgnoreCase)
                || CurrentDisplayValue.Contains(term, StringComparison.OrdinalIgnoreCase)
                || BiosDefault.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (HasMapString && MapString.Contains(term, StringComparison.OrdinalIgnoreCase))
                || Options.Any(o => o.DisplayText.Contains(term, StringComparison.OrdinalIgnoreCase));

            if (!matched) return false;
        }

        return true;
    }

    private void NotifyAllStateChanged()
    {
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(IsDifferentFromBiosDefault));
        OnPropertyChanged(nameof(CanResetToBiosDefault));
        OnPropertyChanged(nameof(CurrentDisplayValue));
        OnPropertyChanged(nameof(RawPreview));
        OnPropertyChanged(nameof(ValueSummaryText));
        OnPropertyChanged(nameof(ValueWarningText));
        OnPropertyChanged(nameof(HasValueSummary));
        OnPropertyChanged(nameof(HasValueWarning));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
