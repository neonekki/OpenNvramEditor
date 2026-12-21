using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace NvramEditor.Core;

public static partial class ScewinParser
{
    private static readonly string[] KnownFieldPrefixes =
    [
        "Setup Question",
        "Help String",
        "Token",
        "Offset",
        "Width",
        "BIOS Default",
        "Options",
        "Value",
        "Map String"
    ];

    [GeneratedRegex(@"^(?<key>[A-Za-z][A-Za-z0-9 ]*?)(?<sep>\s*=\s*)(?<rest>.*)$")]
    private static partial Regex KeyValueRegex();

    [GeneratedRegex(@"^(?<lead>\s*)(?<marker>[*=]?)(?<space>\s*)\[(?<code>[0-9A-Fa-f]+)\](?<label>.*?)(?<comment>\s*//.*)?$")]
    private static partial Regex OptionLineRegex();

    // The writer uses this too, so both always agree on where a value ends.
    [GeneratedRegex(@"^(?<val>.*?)(?<tail>\s*(?:(?<=^|[\s>])//.*)?)$")]
    internal static partial Regex TrailingCommentRegex();

    [GeneratedRegex(@"^HIICrc32\s*=\s*(?<crc>\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex HiiCrcRegex();

    public static NvramDocument ParseFile(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        var (encoding, encodingName, rawText) = DecodeBytesLosslessly(bytes);
        var doc = Parse(rawText, encoding, encodingName);
        doc.FilePath = filePath;
        return doc;
    }

    private static (Encoding Encoding, string DisplayName, string Text) DecodeBytesLosslessly(byte[] bytes)
    {
        (Encoding Encoding, string DisplayName) format = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => (new UTF8Encoding(true, throwOnInvalidBytes: true), "UTF-8 BOM"),
            [0xFF, 0xFE, ..] => (new UnicodeEncoding(false, true, throwOnInvalidBytes: true), "UTF-16 LE"),
            [0xFE, 0xFF, ..] => (new UnicodeEncoding(true, true, throwOnInvalidBytes: true), "UTF-16 BE"),
            _ => (new UTF8Encoding(false, throwOnInvalidBytes: true), "UTF-8")
        };

        try
        {
            var bomLength = format.Encoding.GetPreamble().Length;
            return (format.Encoding, format.DisplayName, format.Encoding.GetString(bytes, bomLength, bytes.Length - bomLength));
        }
        catch (DecoderFallbackException)
        {
            // Latin1 maps every byte to one character, so damaged or legacy ANSI files survive unchanged.
            return (Encoding.Latin1, "ANSI/Latin1", Encoding.Latin1.GetString(bytes));
        }
    }

    public static NvramDocument Parse(string content, Encoding? encoding = null, string? encodingName = null)
    {
        var lineEnding = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var hasTrailingNewline = content.EndsWith('\n');

        var doc = new NvramDocument
        {
            LineEnding = lineEnding,
            HasTrailingNewline = hasTrailingNewline,
            FileEncoding = encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            EncodingDisplayName = encodingName ?? "UTF-8"
        };

        var lineList = doc.RawLines;
        for (var start = 0; start < content.Length;)
        {
            var newline = content.IndexOf('\n', start);
            var end = newline < 0 ? content.Length : newline;
            var ending = newline < 0 ? "" : "\n";
            if (newline > start && content[newline - 1] == '\r')
            {
                end--;
                ending = "\r\n";
            }
            lineList.Add(content[start..end]);
            doc.LineEndings.Add(ending);
            start = newline < 0 ? content.Length : newline + 1;
        }

        var headerLines = new List<string>();
        NvramQuestion? current = null;
        string? activeMultiLineField = null;

        for (var i = 0; i < lineList.Count; i++)
        {
            var line = lineList[i];
            var trimmed = line.Trim();

            if (current is null)
            {
                var crcMatch = HiiCrcRegex().Match(trimmed);
                if (crcMatch.Success)
                {
                    doc.HiiCrc32 = crcMatch.Groups["crc"].Value;
                }

                if (!IsKnownKeyLine(line, out _, out _))
                {
                    if (trimmed.Length > 0)
                        headerLines.Add(trimmed);
                    continue;
                }
            }

            if (trimmed.Length == 0)
            {
                if (current is not null)
                {
                    activeMultiLineField = null;
                }
                continue;
            }

            if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(';'))
            {
                if (current is null)
                    headerLines.Add(trimmed);
                continue;
            }

            if (IsKnownKeyLine(line, out var key, out var rest))
            {
                if (key.Equals("Setup Question", StringComparison.OrdinalIgnoreCase))
                {
                    if (current is not null)
                    {
                        FinalizeQuestion(current);
                        doc.Questions.Add(current);
                    }

                    current = new NvramQuestion
                    {
                        Index = doc.Questions.Count,
                        StartLineIndex = i,
                        EndLineIndex = i,
                        FileEncoding = doc.FileEncoding,
                        SetupQuestion = StripTrailingComment(rest).Trim()
                    };
                    activeMultiLineField = null;
                    continue;
                }

                if (current is null)
                    continue;

                current.EndLineIndex = i;
                activeMultiLineField = null;

                switch (key)
                {
                    case "Help String":
                        current.HelpString = rest.Trim();
                        activeMultiLineField = "Help String";
                        break;
                    case "Token":
                        // SCEWIN writes Token before Value and Options, so earlier ones are help text.
                        current.Options.Clear();
                        current.ValueLineIndex = null;
                        current.OriginalValue = current.CurrentValue = string.Empty;
                        current.Token = StripTrailingComment(rest).Trim();
                        break;
                    case "Offset":
                        current.Offset = StripTrailingComment(rest).Trim();
                        break;
                    case "Width":
                        current.Width = StripTrailingComment(rest).Trim();
                        break;
                    case "BIOS Default":
                        current.BiosDefault = StripTrailingComment(rest).Trim();
                        break;
                    case "Map String":
                        current.MapString = StripTrailingComment(rest).Trim();
                        break;
                    case "Options":
                        current.Kind = NvramQuestionKind.Options;
                        activeMultiLineField = "Options";
                        TryAddOption(current, i, rest, isFirstLine: true);
                        break;
                    case "Value":
                        current.Kind = NvramQuestionKind.NumericOrValue;
                        current.ValueLineIndex = i;
                        var val = StripTrailingComment(rest).Trim();
                        current.OriginalValue = val;
                        current.CurrentValue = val;
                        break;
                }
            }
            else if (current is not null)
            {
                if (activeMultiLineField == "Options")
                {
                    if (TryAddOption(current, i, line, isFirstLine: false))
                    {
                        current.EndLineIndex = i;
                    }
                }
                else if (activeMultiLineField == "Help String")
                {
                    // Avoid accidentally absorbing an unknown "Key = Value" field line into Help String
                    if (!line.StartsWith(' ') && !line.StartsWith('\t') && IsKeyLine(line, out _, out _))
                    {
                        activeMultiLineField = null;
                        current.EndLineIndex = i;
                    }
                    else
                    {
                        current.EndLineIndex = i;
                        current.HelpString = string.IsNullOrEmpty(current.HelpString)
                            ? trimmed
                            : $"{current.HelpString}\n{trimmed}";
                    }
                }
            }
        }

        if (current is not null)
        {
            FinalizeQuestion(current);
            doc.Questions.Add(current);
        }

        // Mark duplicate Setup Question names (common for hidden/secret settings)
        var nameCounts = doc.Questions
            .GroupBy(q => q.SetupQuestion, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var q in doc.Questions)
        {
            if (nameCounts.TryGetValue(q.SetupQuestion, out var count) && count > 1)
                q.HasDuplicateName = true;
        }

        doc.HeaderSummary = string.Join(" | ", headerLines.Take(4));
        return doc;
    }

    private static bool IsKeyLine(string line, out string key, out string rest)
    {
        var match = KeyValueRegex().Match(line);
        if (match.Success)
        {
            key = match.Groups["key"].Value.Trim();
            rest = match.Groups["rest"].Value;
            return true;
        }
        key = string.Empty;
        rest = string.Empty;
        return false;
    }

    private static bool IsKnownKeyLine(string line, out string key, out string rest)
    {
        if (IsKeyLine(line, out key, out rest))
        {
            foreach (var known in KnownFieldPrefixes)
            {
                if (key.Equals(known, StringComparison.OrdinalIgnoreCase))
                {
                    key = known;
                    return true;
                }
            }
        }
        return false;
    }

    private static bool TryAddOption(NvramQuestion question, int lineIndex, string text, bool isFirstLine)
    {
        var match = OptionLineRegex().Match(text);
        if (!match.Success)
            return false;

        var marker = match.Groups["marker"].Value;
        var isSelected = marker == "*";
        var code = match.Groups["code"].Value;
        var label = match.Groups["label"].Value.Trim();

        question.Options.Add(new NvramOption
        {
            LineIndex = lineIndex,
            Code = code,
            Label = label,
            IsFirstLine = isFirstLine,
            IsSelected = isSelected,
            OriginalIsSelected = isSelected
        });
        return true;
    }

    private static void FinalizeQuestion(NvramQuestion question)
    {
        if (question.Options.Count > 0)
            question.Kind = NvramQuestionKind.Options;
        else if (question.ValueLineIndex.HasValue)
            question.Kind = NvramQuestionKind.NumericOrValue;
        else
            question.Kind = NvramQuestionKind.ReadOnlyOrUnknown;
    }

    private static string StripTrailingComment(string text)
    {
        var match = TrailingCommentRegex().Match(text);
        return match.Success ? match.Groups["val"].Value : text;
    }
}
