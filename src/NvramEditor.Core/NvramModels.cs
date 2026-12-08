namespace NvramEditor.Core;

public enum NvramQuestionKind
{
    Options,
    NumericOrValue,
    ReadOnlyOrUnknown
}

public sealed class NvramOption
{
    public required int LineIndex { get; init; }
    public required string Code { get; init; }
    public required string Label { get; init; }
    public required bool IsFirstLine { get; init; }
    public bool IsSelected { get; set; }
    public bool OriginalIsSelected { get; init; }

    public string DisplayText => string.IsNullOrWhiteSpace(Label)
        ? $"[{Code}]"
        : $"[{Code}] {Label}";
}

public sealed class NvramQuestion
{
    public required int Index { get; init; }
    public required int StartLineIndex { get; init; }
    public required int EndLineIndex { get; set; }

    public string SetupQuestion { get; set; } = string.Empty;
    public string HelpString { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public string Offset { get; set; } = string.Empty;
    public string Width { get; set; } = string.Empty;
    public string BiosDefault { get; set; } = string.Empty;

    public NvramQuestionKind Kind { get; set; } = NvramQuestionKind.ReadOnlyOrUnknown;

    public List<NvramOption> Options { get; } = [];

    public int? ValueLineIndex { get; set; }
    public string OriginalValue { get; set; } = string.Empty;
    public string CurrentValue { get; set; } = string.Empty;

    public bool HasDuplicateName { get; set; }

    public bool IsModified
    {
        get
        {
            if (Kind == NvramQuestionKind.Options)
            {
                return Options.Any(o => o.IsSelected != o.OriginalIsSelected);
            }
            if (Kind == NvramQuestionKind.NumericOrValue)
            {
                return !string.Equals(CurrentValue, OriginalValue, StringComparison.Ordinal);
            }
            return false;
        }
    }

    public string CurrentDisplayValue
    {
        get
        {
            if (Kind == NvramQuestionKind.Options)
            {
                var selected = Options.FirstOrDefault(o => o.IsSelected);
                return selected?.DisplayText ?? "(none)";
            }
            if (Kind == NvramQuestionKind.NumericOrValue)
            {
                return CurrentValue;
            }
            return "(read-only)";
        }
    }

    public string OriginalDisplayValue
    {
        get
        {
            if (Kind == NvramQuestionKind.Options)
            {
                var selected = Options.FirstOrDefault(o => o.OriginalIsSelected);
                return selected?.DisplayText ?? "(none)";
            }
            if (Kind == NvramQuestionKind.NumericOrValue)
            {
                return OriginalValue;
            }
            return "(read-only)";
        }
    }

    public void RevertToOriginal()
    {
        if (Kind == NvramQuestionKind.Options)
        {
            foreach (var opt in Options)
            {
                opt.IsSelected = opt.OriginalIsSelected;
            }
        }
        else if (Kind == NvramQuestionKind.NumericOrValue)
        {
            CurrentValue = OriginalValue;
        }
    }

    public bool TryResetToBiosDefault()
    {
        if (string.IsNullOrWhiteSpace(BiosDefault))
            return false;

        if (Kind == NvramQuestionKind.Options)
        {
            var trimmed = BiosDefault.Trim();
            // Match "[XX]" prefix if present
            if (trimmed.StartsWith('['))
            {
                var closeIdx = trimmed.IndexOf(']');
                if (closeIdx > 1)
                {
                    var code = trimmed[1..closeIdx];
                    var match = Options.FirstOrDefault(o =>
                        string.Equals(o.Code, code, StringComparison.OrdinalIgnoreCase));
                    if (match is not null)
                    {
                        foreach (var opt in Options)
                            opt.IsSelected = ReferenceEquals(opt, match);
                        return true;
                    }
                }
            }
            return false;
        }

        if (Kind == NvramQuestionKind.NumericOrValue)
        {
            CurrentValue = BiosDefault.Trim();
            return true;
        }

        return false;
    }
}

public sealed class NvramDocument
{
    public string? FilePath { get; set; }
    public string LineEnding { get; init; } = "\r\n";
    public bool HasTrailingNewline { get; init; } = true;
    public List<string> RawLines { get; } = [];
    public List<NvramQuestion> Questions { get; } = [];
    public string HeaderSummary { get; set; } = string.Empty;

    public int ModifiedCount => Questions.Count(q => q.IsModified);
}
