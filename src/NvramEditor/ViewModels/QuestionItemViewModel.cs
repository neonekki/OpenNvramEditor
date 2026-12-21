using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using NvramEditor.Core;

namespace NvramEditor.ViewModels;

// The option is stored by index because codes can repeat inside one question. -1 means none selected.
public sealed record QuestionStateSnapshot(int SelectedOptionIndex, string Value);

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
            // A radio group unchecks the old button before it checks the new one. Acting on that false
            // would record "nothing selected" as the state to undo to.
            if (value && !_model.IsSelected) _onSelected(this);
        }
    }

    public void SyncFromModel()
    {
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(IsOriginal));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class QuestionItemViewModel : INotifyPropertyChanged
{
    private readonly NvramQuestion _model;
    private readonly NvramDocument _doc;
    private readonly Action<QuestionItemViewModel, QuestionStateSnapshot, QuestionStateSnapshot, string, bool> _onEditCommitted;
    private readonly Action<QuestionItemViewModel> _onPinToggled;
    private bool _isPinned;
    private string? _searchIndex;

    public QuestionItemViewModel(
        NvramQuestion model,
        NvramDocument doc,
        bool isPinned,
        Action<QuestionItemViewModel, QuestionStateSnapshot, QuestionStateSnapshot, string, bool> onEditCommitted,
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
            NotifyAllStateChanged();
            _onEditCommitted(this, before, CaptureSnapshot(), $"Edit '{SetupQuestion}'", true);
        }
    }

    public string? ValueSummaryText => _model.ValidateCurrentValue().SummaryText;
    public string? ValueWarningText => _model.ValidateCurrentValue().WarningText;
    public bool HasValueSummary => !string.IsNullOrWhiteSpace(ValueSummaryText);
    public bool HasValueWarning => !string.IsNullOrWhiteSpace(ValueWarningText);

    public string RawPreview => ScewinWriter.FormatQuestionPreview(_doc, _model);

    public QuestionStateSnapshot CaptureSnapshot() =>
        new(_model.Options.FindIndex(o => o.IsSelected), _model.CurrentValue);

    public void ApplySnapshotSilently(QuestionStateSnapshot snapshot)
    {
        if (_model.Kind == NvramQuestionKind.Options)
        {
            for (var i = 0; i < _model.Options.Count; i++)
                _model.Options[i].IsSelected = i == snapshot.SelectedOptionIndex;
        }
        else if (_model.Kind == NvramQuestionKind.NumericOrValue)
        {
            _model.CurrentValue = snapshot.Value;
        }

        SyncFromModel();
    }

    public void SyncFromModel()
    {
        foreach (var opt in Options) opt.SyncFromModel();
        OnPropertyChanged(nameof(EditableValue));
        OnPropertyChanged(nameof(OriginalDisplayValue));
        NotifyAllStateChanged();
    }

    private void OnOptionSelected(OptionItemViewModel selected) => Commit($"Change '{SetupQuestion}'", () =>
    {
        foreach (var opt in Options)
            opt.Model.IsSelected = ReferenceEquals(opt, selected);
        return true;
    });

    public void Revert()
    {
        if (!IsModified) return;
        Commit($"Revert '{SetupQuestion}'", () =>
        {
            _model.RevertToOriginal();
            return true;
        });
    }

    public bool ResetToBiosDefault() =>
        Commit($"Reset '{SetupQuestion}' to BIOS Default", _model.TryResetToBiosDefault);

    private bool Commit(string description, Func<bool> mutate)
    {
        var before = CaptureSnapshot();
        if (!mutate()) return false;
        var after = CaptureSnapshot();
        SyncFromModel();
        if (before != after)
            _onEditCommitted(this, before, after, description, false);
        return true;
    }

    public bool MatchesSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;

        // Everything except the current value is fixed for the life of the document.
        _searchIndex ??= string.Join('\n',
            [SetupQuestion, Token, Offset, _model.HelpString, BiosDefault, MapString, .. Options.Select(o => o.DisplayText)]);
        var current = CurrentDisplayValue;

        foreach (var term in query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!_searchIndex.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !current.Contains(term, StringComparison.OrdinalIgnoreCase))
                return false;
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
