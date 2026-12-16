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

            return Kind == NvramQuestionKind.NumericOrValue;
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
                return defOpt is not null && !defOpt.IsSelected;
            }

            if (Kind == NvramQuestionKind.NumericOrValue)
            {
                var normalizedDefault = NormalizeBiosDefaultValue();
                return !string.Equals(CurrentValue.Trim(), normalizedDefault, StringComparison.OrdinalIgnoreCase);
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
            var match = FindBiosDefaultOption();
            if (match is not null)
            {
                foreach (var opt in Options)
                    opt.IsSelected = ReferenceEquals(opt, match);
                return true;
            }
            return false;
        }

        if (Kind == NvramQuestionKind.NumericOrValue)
        {
            CurrentValue = NormalizeBiosDefaultValue();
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
                var byCode = Options.FirstOrDefault(o =>
                    string.Equals(o.Code, code, StringComparison.OrdinalIgnoreCase));
                if (byCode is not null)
                    return byCode;
            }
        }

        return Options.FirstOrDefault(o =>
            string.Equals(o.Label, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public string NormalizeBiosDefaultValue()
    {
        var def = BiosDefault.Trim();
        var orig = OriginalValue.Trim();
        var origWrapped = orig.StartsWith('<') && orig.EndsWith('>') && orig.Length >= 2;
        var defWrapped = def.StartsWith('<') && def.EndsWith('>') && def.Length >= 2;

        if (origWrapped && !defWrapped)
            return $"<{def}>";
        if (!origWrapped && defWrapped)
            return def[1..^1];
        return def;
    }

    public ValueValidationInfo ValidateCurrentValue()
    {
        if (Kind != NvramQuestionKind.NumericOrValue)
            return new ValueValidationInfo(false, true, null, null, null, null, null);

        int? widthBytes = null;
        if (!string.IsNullOrWhiteSpace(Width) &&
            int.TryParse(Width.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var wb) &&
            wb > 0 && wb <= 8)
        {
            widthBytes = wb;
        }

        ulong? maxAllowed = widthBytes switch
        {
            1 => byte.MaxValue,
            2 => ushort.MaxValue,
            4 => uint.MaxValue,
            8 => ulong.MaxValue,
            int n when n > 0 && n < 8 => (1UL << (n * 8)) - 1UL,
            _ => null
        };

        var raw = CurrentValue.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return new ValueValidationInfo(false, false, null, "Value cannot be empty.", null, maxAllowed, widthBytes);
        }

        var origTrim = OriginalValue.Trim();
        var expectedWrapped = origTrim.StartsWith('<') && origTrim.EndsWith('>');
        var isWrapped = raw.StartsWith('<') && raw.EndsWith('>') && raw.Length >= 2;

        string? formatWarning = null;
        if (expectedWrapped && !isWrapped)
        {
            formatWarning = "Original value used angle brackets (e.g. <0>); SCEWIN may require <...> formatting.";
        }

        var inner = isWrapped ? raw[1..^1].Trim() : raw;
        if (TryParseUnsignedInteger(inner, out var numVal))
        {
            var rangeStr = maxAllowed.HasValue
                ? $"Range: 0–{maxAllowed.Value:N0} ({widthBytes}B)"
                : null;
            var summary = rangeStr is not null
                ? $"Dec: {numVal:N0}  ·  Hex: 0x{numVal:X}  ·  {rangeStr}"
                : $"Dec: {numVal:N0}  ·  Hex: 0x{numVal:X}";

            if (maxAllowed.HasValue && numVal > maxAllowed.Value)
            {
                var warn = $"Value {numVal:N0} exceeds {widthBytes}-byte maximum ({maxAllowed.Value:N0} / 0x{maxAllowed.Value:X}).";
                return new ValueValidationInfo(true, false, summary, warn, numVal, maxAllowed, widthBytes);
            }

            return new ValueValidationInfo(true, formatWarning is null, summary, formatWarning, numVal, maxAllowed, widthBytes);
        }

        return new ValueValidationInfo(false, formatWarning is null, null, formatWarning, null, maxAllowed, widthBytes);
    }

    private static bool TryParseUnsignedInteger(string text, out ulong value)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return ulong.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }
        return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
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
    public List<NvramQuestion> Questions { get; } = [];
    public string HeaderSummary { get; set; } = string.Empty;

    public int ModifiedCount => Questions.Count(q => q.IsModified);
    public int NonDefaultCount => Questions.Count(q => q.IsDifferentFromBiosDefault);
}
