using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using NvramEditor.Core;

namespace NvramEditor.ViewModels;

public sealed class OptionItemViewModel : INotifyPropertyChanged
{
    private readonly NvramOption _model;
    private readonly Action<OptionItemViewModel> _onSelected;

    public OptionItemViewModel(NvramOption model, Action<OptionItemViewModel> onSelected)
    {
        _model = model;
        _onSelected = onSelected;
    }

    public NvramOption Model => _model;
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
            _model.IsSelected = value;
            OnPropertyChanged();
            if (value)
            {
                _onSelected(this);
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
    private readonly Action _onChanged;

    public QuestionItemViewModel(NvramQuestion model, NvramDocument doc, Action onChanged)
    {
        _model = model;
        _doc = doc;
        _onChanged = onChanged;

        Options = new ObservableCollection<OptionItemViewModel>(
            model.Options.Select(o => new OptionItemViewModel(o, OnOptionSelected)));
    }

    public NvramQuestion Model => _model;
    public string SetupQuestion => string.IsNullOrWhiteSpace(_model.SetupQuestion) ? "(Unnamed Setting)" : _model.SetupQuestion;
    public string HelpString => string.IsNullOrWhiteSpace(_model.HelpString) ? "No help string provided in nvram.txt." : _model.HelpString;
    public string Token => _model.Token;
    public string Offset => _model.Offset;
    public string Width => _model.Width;
    public string BiosDefault => string.IsNullOrWhiteSpace(_model.BiosDefault) ? "-" : _model.BiosDefault;
    public string LineRange => $"L{_model.StartLineIndex + 1}–L{_model.EndLineIndex + 1}";
    public NvramQuestionKind Kind => _model.Kind;
    public bool IsOptionsKind => _model.Kind == NvramQuestionKind.Options;
    public bool IsValueKind => _model.Kind == NvramQuestionKind.NumericOrValue;
    public bool IsReadOnlyKind => _model.Kind == NvramQuestionKind.ReadOnlyOrUnknown;
    public bool HasDuplicateName => _model.HasDuplicateName;
    public bool IsModified => _model.IsModified;
    public string CurrentDisplayValue => _model.CurrentDisplayValue;
    public string OriginalDisplayValue => _model.OriginalDisplayValue;

    public ObservableCollection<OptionItemViewModel> Options { get; }

    public string EditableValue
    {
        get => _model.CurrentValue;
        set
        {
            if (string.Equals(_model.CurrentValue, value, StringComparison.Ordinal)) return;
            _model.CurrentValue = value;
            NotifyStateChanged();
        }
    }

    public string RawPreview
    {
        get
        {
            var start = Math.Max(0, _model.StartLineIndex);
            var end = Math.Min(_doc.RawLines.Count - 1, _model.EndLineIndex);
            if (end < start) return string.Empty;

            var previewLines = new List<string>(end - start + 1);
            for (var i = start; i <= end; i++)
            {
                var line = _doc.RawLines[i];
                if (_model.IsModified)
                {
                    if (_model.Kind == NvramQuestionKind.Options)
                    {
                        var opt = _model.Options.FirstOrDefault(o => o.LineIndex == i);
                        if (opt is not null)
                        {
                            line = FormatOptionPreviewLine(line, opt);
                        }
                    }
                    else if (_model.Kind == NvramQuestionKind.NumericOrValue && _model.ValueLineIndex == i)
                    {
                        line = FormatValuePreviewLine(line, _model.CurrentValue);
                    }
                }
                previewLines.Add(line);
            }
            return string.Join(Environment.NewLine, previewLines);
        }
    }

    private static string FormatOptionPreviewLine(string line, NvramOption opt)
    {
        if (opt.IsFirstLine)
        {
            var eqIdx = line.IndexOf('=');
            if (eqIdx >= 0)
            {
                var before = line[..(eqIdx + 1)];
                var after = line[(eqIdx + 1)..].TrimStart();
                if (after.StartsWith('*') || after.StartsWith('='))
                    after = after[1..];
                return opt.IsSelected ? $"{before}*{after}" : $"{before}{after}";
            }
        }
        else
        {
            var trimmed = line.TrimStart();
            var lead = line[..(line.Length - trimmed.Length)];
            if (trimmed.StartsWith('*') || trimmed.StartsWith('='))
                trimmed = trimmed[1..];
            var marker = opt.IsSelected ? "*" : "=";
            return $"{lead}{marker}{trimmed}";
        }
        return line;
    }

    private static string FormatValuePreviewLine(string line, string newVal)
    {
        var eqIdx = line.IndexOf('=');
        if (eqIdx < 0) return line;
        var prefix = line[..(eqIdx + 1)];
        var rest = line[(eqIdx + 1)..];
        var commentIdx = rest.IndexOf("//", StringComparison.Ordinal);
        var comment = commentIdx >= 0 ? " " + rest[commentIdx..].TrimStart() : string.Empty;
        return $"{prefix}{newVal}{comment}";
    }

    private void OnOptionSelected(OptionItemViewModel selected)
    {
        foreach (var opt in Options)
        {
            if (!ReferenceEquals(opt, selected) && opt.Model.IsSelected)
            {
                opt.Model.IsSelected = false;
                opt.SyncFromModel();
            }
        }
        NotifyStateChanged();
    }

    public void Revert()
    {
        _model.RevertToOriginal();
        foreach (var opt in Options) opt.SyncFromModel();
        OnPropertyChanged(nameof(EditableValue));
        NotifyStateChanged();
    }

    public bool ResetToBiosDefault()
    {
        if (!_model.TryResetToBiosDefault())
            return false;
        foreach (var opt in Options) opt.SyncFromModel();
        OnPropertyChanged(nameof(EditableValue));
        NotifyStateChanged();
        return true;
    }

    public bool MatchesSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;

        return SetupQuestion.Contains(query, StringComparison.OrdinalIgnoreCase)
            || Token.Contains(query, StringComparison.OrdinalIgnoreCase)
            || Offset.Contains(query, StringComparison.OrdinalIgnoreCase)
            || HelpString.Contains(query, StringComparison.OrdinalIgnoreCase)
            || Options.Any(o => o.DisplayText.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void NotifyStateChanged()
    {
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(CurrentDisplayValue));
        OnPropertyChanged(nameof(RawPreview));
        _onChanged();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
