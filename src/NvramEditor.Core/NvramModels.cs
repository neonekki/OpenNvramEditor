using System.Globalization;
using System.Text;

namespace NvramEditor.Core;

public enum NvramQuestionKind
{
    Options,
    NumericOrValue,
    ReadOnlyOrUnknown
}

public sealed record ValueValidationInfo(
    bool IsNumeric,
    bool IsValid,
    string? SummaryText,
    string? WarningText,
    ulong? NumericValue,
    ulong? MaxAllowedValue,
    int? WidthBytes);

public sealed class NvramOption
{
    public required int LineIndex { get; init; }
    public required string Code { get; init; }
    public required string Label { get; init; }
    public required bool IsFirstLine { get; init; }
    public bool IsSelected { get; set; }
    public bool OriginalIsSelected { get; internal set; }

    public string DisplayText => string.IsNullOrWhiteSpace(Label)
        ? $"[{Code}]"
        : $"[{Code}] {Label}";
}

public sealed class NvramQuestion
{
    public required int Index { get; init; }
    public required int StartLineIndex { get; init; }
    public required int EndLineIndex { get; set; }
    internal Encoding? FileEncoding { get; init; }

    public string SetupQuestion { get; set; } = string.Empty;
    public string HelpString { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public string Offset { get; set; } = string.Empty;
    public string Width { get; set; } = string.Empty;
    public string BiosDefault { get; set; } = string.Empty;
    public string MapString { get; set; } = string.Empty;

    public NvramQuestionKind Kind { get; set; } = NvramQuestionKind.ReadOnlyOrUnknown;

    public List<NvramOption> Options { get; } = [];

    public int? ValueLineIndex { get; set; }
    public string OriginalValue { get; set; } = string.Empty;
    public string CurrentValue { get; set; } = string.Empty;

    public bool HasDuplicateName { get; set; }

    public string UniqueKey => $"{SetupQuestion}|{Token}|{Offset}";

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

    public bool HasValidBiosDefault
    {
        get
        {
            if (string.IsNullOrWhiteSpace(BiosDefault))
                return false;

            if (Kind == NvramQuestionKind.Options)
                return FindBiosDefaultOption() is not null;

            return Kind == NvramQuestionKind.NumericOrValue && IsAcceptable(NormalizeBiosDefaultValue());
        }
    }

    public bool IsDifferentFromBiosDefault
    {
        get
        {
            if (string.IsNullOrWhiteSpace(BiosDefault))
                return false;

            if (Kind == NvramQuestionKind.Options)
            {
                var defOpt = FindBiosDefaultOption();
                return defOpt is not null && Options.Any(o => o.IsSelected != ReferenceEquals(o, defOpt));
            }

            if (Kind == NvramQuestionKind.NumericOrValue)
            {
                var normalizedDefault = NormalizeBiosDefaultValue();
                return !SameNumber(CurrentValue, normalizedDefault)
                    && !string.Equals(CurrentValue.Trim(), normalizedDefault, StringComparison.OrdinalIgnoreCase);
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
                return DescribeSelection(Options.Where(o => o.IsSelected));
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
                return DescribeSelection(Options.Where(o => o.OriginalIsSelected));
            }
            if (Kind == NvramQuestionKind.NumericOrValue)
            {
                return OriginalValue;
            }
            return "(read-only)";
        }
    }

    /// <summary>The selected option, or null when zero or several options carry a star.</summary>
    internal NvramOption? SelectedOption
    {
        get
        {
            var selected = Options.Where(o => o.IsSelected).Take(2).ToList();
            return selected.Count == 1 ? selected[0] : null;
        }
    }

    public bool IsValid => !IsModified || ValidateCurrentValue().IsValid;

    // An original value is always fine to write back, even when it breaks the rules for new values.
    internal bool IsAcceptable(string value) =>
        string.Equals(value, OriginalValue, StringComparison.Ordinal) || Validate(value).IsValid;

    internal void Select(NvramOption option)
    {
        foreach (var opt in Options)
            opt.IsSelected = ReferenceEquals(opt, option);
    }

    internal void AcceptChanges()
    {
        foreach (var opt in Options)
            opt.OriginalIsSelected = opt.IsSelected;
        OriginalValue = CurrentValue;
    }

    /// <summary>
    /// Finds the option that means the same thing in another file. A same code with a different
    /// label is no match: after a BIOS update the code can stand for another setting.
    /// </summary>
    internal NvramOption? MatchOption(string? code, string? label)
    {
        code = code?.Trim() ?? string.Empty;
        label = label?.Trim() ?? string.Empty;

        var sameCode = Options.Where(o => string.Equals(o.Code, code, StringComparison.OrdinalIgnoreCase)).ToList();
        var exact = sameCode.FirstOrDefault(o => string.Equals(o.Label, label, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact;

        if (label.Length > 0)
        {
            var sameLabel = Options.Where(o => string.Equals(o.Label, label, StringComparison.OrdinalIgnoreCase)).ToList();
            if (sameLabel.Count == 1)
                return sameLabel[0];
        }

        return sameCode.Count == 1 && (label.Length == 0 || sameCode[0].Label.Length == 0) ? sameCode[0] : null;
    }

    private static string DescribeSelection(IEnumerable<NvramOption> selected)
    {
        var text = string.Join(", ", selected.Select(o => o.DisplayText));
        return text.Length == 0 ? "(none)" : text;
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
            var match = FindBiosDefaultOption();
            if (match is not null)
            {
                Select(match);
                return true;
            }
            return false;
        }

        if (Kind == NvramQuestionKind.NumericOrValue)
        {
            var value = NormalizeBiosDefaultValue();
            if (!IsAcceptable(value))
                return false;
            CurrentValue = value;
            return true;
        }

        return false;
    }

    public NvramOption? FindBiosDefaultOption()
    {
        if (Kind != NvramQuestionKind.Options || string.IsNullOrWhiteSpace(BiosDefault))
            return null;

        var trimmed = BiosDefault.Trim();
        if (trimmed.StartsWith('['))
        {
            var closeIdx = trimmed.IndexOf(']');
            if (closeIdx > 1)
            {
                var code = trimmed[1..closeIdx];
                var label = trimmed[(closeIdx + 1)..].Trim();
                var byCode = Options.Where(o => string.Equals(o.Code, code, StringComparison.OrdinalIgnoreCase)).ToList();
                var match = byCode.FirstOrDefault(o => string.Equals(o.Label, label, StringComparison.OrdinalIgnoreCase))
                    ?? (byCode.Count == 1 ? byCode[0] : null);
                if (match is not null)
                    return match;
            }
        }

        return Options.FirstOrDefault(o =>
            string.Equals(o.Label, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public string NormalizeBiosDefaultValue() => MatchBrackets(BiosDefault);

    /// <summary>Adds or removes angle brackets so the value looks like the original one.</summary>
    internal string MatchBrackets(string value)
    {
        value = value.Trim();
        var original = OriginalValue.Trim();
        if (original.Length == 0 || IsWrapped(original) == IsWrapped(value))
            return value;
        return IsWrapped(value) ? value[1..^1] : $"<{value}>";
    }

    public ValueValidationInfo ValidateCurrentValue()
    {
        if (Kind == NvramQuestionKind.Options && IsModified && SelectedOption is null)
            return new ValueValidationInfo(false, false, null, "Exactly one option must be selected.", null, null, null);
        if (Kind != NvramQuestionKind.NumericOrValue)
            return new ValueValidationInfo(false, true, null, null, null, null, null);
        return Validate(CurrentValue);
    }

    internal ValueValidationInfo Validate(string value)
    {
        int? widthBytes = null;
        if (int.TryParse(Width.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var wb) &&
            wb is > 0 and <= 8)
        {
            widthBytes = wb;
        }

        ulong? maxAllowed = widthBytes is int n ? ulong.MaxValue >> (64 - n * 8) : null;

        ValueValidationInfo Result(bool isNumeric, string? warning, string? summary = null, ulong? number = null) =>
            new(isNumeric, warning is null, summary, warning, number, maxAllowed, widthBytes);

        if (FindUnsafeText(value) is string unsafeText)
            return Result(false, unsafeText);

        var raw = value.Trim();
        var inner = Unwrap(raw);
        if (inner.Length == 0)
            return Result(false, "Value cannot be empty.");

        var original = OriginalValue.Trim();
        string? formatWarning = null;
        if (original.Length > 0 && IsWrapped(original) != IsWrapped(raw))
        {
            formatWarning = IsWrapped(original)
                ? "Original value used angle brackets (e.g. <0>); SCEWIN may require <...> formatting."
                : "Original value had no angle brackets; remove < and >.";
        }

        var originalInner = Unwrap(original);
        var defaultInner = Unwrap(BiosDefault);
        var isBareHex = IsBareHex(originalInner, widthBytes);
        var isSigned = IsNegativeNumber(originalInner) || IsNegativeNumber(defaultInner);
        // An empty original says nothing about the type, so the BIOS default decides.
        var expectsNumber = isBareHex || isSigned
            || TryParseUnsignedInteger(originalInner.Length > 0 ? originalInner : defaultInner, out _);

        if (originalInner.Length > 0 && !expectsNumber)
            return Result(false, formatWarning);

        if (isSigned && IsNegativeNumber(inner))
        {
            var limit = 1UL << ((widthBytes ?? 8) * 8 - 1);
            TryParseUnsignedInteger(inner[1..], out var magnitude);
            return Result(true, magnitude > limit ? $"Value is below the minimum of -{limit:N0}." : formatWarning, $"Dec: {inner}");
        }

        ulong number;
        if (isBareHex)
        {
            var digits = inner.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? inner[2..] : inner;
            if (!ulong.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out number))
                return Result(false, "Original value is hex; use only 0-9 and A-F.");
        }
        else if (!TryParseUnsignedInteger(inner, out number))
        {
            if (!expectsNumber)
                return Result(false, formatWarning);
            return Result(false, inner.StartsWith('-')
                ? "Negative values are not allowed here."
                : "Not a valid number. Use decimal digits, or hex with a 0x prefix.");
        }

        var summary = $"Dec: {number:N0}  \u00B7  Hex: 0x{number:X}";
        if (maxAllowed is ulong max)
        {
            summary += $"  \u00B7  Range: 0 to {max:N0} ({widthBytes}B)";
            if (number > max)
                return Result(true, $"Value {number:N0} exceeds {widthBytes}-byte maximum ({max:N0} / 0x{max:X}).", summary, number);
        }
        return Result(true, formatWarning, summary, number);
    }

    /// <summary>Returns a warning when the text would break the file structure, else null.</summary>
    internal string? FindUnsafeText(string value)
    {
        if (value.Any(char.IsControl))
            return "Value cannot contain line breaks, tabs or other control characters.";
        if (value.Contains("//", StringComparison.Ordinal))
            return "Value cannot contain //, it starts a comment.";
        if (FileEncoding is not null)
        {
            try
            {
                ScewinWriter.ToStrict(FileEncoding).GetByteCount(value);
            }
            catch (EncoderFallbackException)
            {
                return "Value contains a character that this file's encoding cannot store.";
            }
        }
        return null;
    }

    internal static bool SameNumber(string a, string b) =>
        TryParseUnsignedInteger(Unwrap(a), out var x) && TryParseUnsignedInteger(Unwrap(b), out var y) && x == y;

    private static bool IsWrapped(string text) => text.Length >= 2 && text[0] == '<' && text[^1] == '>';

    private static string Unwrap(string text)
    {
        text = text.Trim();
        return IsWrapped(text) ? text[1..^1].Trim() : text;
    }

    // "1F" in a 1-byte setting is hex. Without a digit or a fitting width it may be a word like "FADE".
    private static bool IsBareHex(string text, int? widthBytes) =>
        !TryParseUnsignedInteger(text, out _)
        && text.Length <= widthBytes * 2
        && text.Any(char.IsAsciiDigit)
        && text.All(char.IsAsciiHexDigit);

    private static bool IsNegativeNumber(string text) =>
        text.StartsWith('-') && TryParseUnsignedInteger(text[1..], out _);

    private static bool TryParseUnsignedInteger(string text, out ulong value) =>
        text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ulong.TryParse(text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
            : ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}

public sealed class NvramDocument
{
    public string? FilePath { get; set; }
    public string LineEnding { get; init; } = "\r\n";
    public bool HasTrailingNewline { get; init; } = true;
    public Encoding FileEncoding { get; init; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    public string EncodingDisplayName { get; init; } = "UTF-8";
    public string HiiCrc32 { get; set; } = string.Empty;
    public List<string> RawLines { get; } = [];
    /// <summary>The ending of each line in RawLines. Empty for a last line without newline.</summary>
    public List<string> LineEndings { get; } = [];
    public List<NvramQuestion> Questions { get; } = [];
    public string HeaderSummary { get; set; } = string.Empty;

    public int ModifiedCount => Questions.Count(q => q.IsModified);
    public int NonDefaultCount => Questions.Count(q => q.IsDifferentFromBiosDefault);
    public IEnumerable<NvramQuestion> InvalidQuestions => Questions.Where(q => !q.IsValid);

    /// <summary>Makes the current state the new original. Call after a successful save.</summary>
    public void AcceptChanges()
    {
        foreach (var q in Questions.Where(q => q.IsModified))
        {
            ScewinWriter.ApplyQuestionToLines(this, q, RawLines, 0);
            q.AcceptChanges();
        }
    }
}
