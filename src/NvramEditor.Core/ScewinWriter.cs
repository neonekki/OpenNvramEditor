using System.IO;
using System.Text.RegularExpressions;

namespace NvramEditor.Core;

public static partial class ScewinWriter
{
    [GeneratedRegex(@"^(?<prefix>Options\s*=\s*)(?<marker>[*=]?)(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex FirstOptionLineRegex();

    [GeneratedRegex(@"^(?<lead>\s*)(?<marker>[*=]?)(?<rest>.*)$")]
    private static partial Regex ContinuationOptionLineRegex();

    [GeneratedRegex(@"^(?<prefix>Value\s*=\s*)(?<val>.*?)(?<comment>\s+//.*|\t//.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ValueLineRegex();

    public static string Serialize(NvramDocument doc)
    {
        var lines = doc.RawLines.ToArray();

        foreach (var q in doc.Questions)
        {
            if (!q.IsModified)
                continue;

            ApplyQuestionToLines(q, lines);
        }

        var joined = string.Join(doc.LineEnding, lines);
        return doc.HasTrailingNewline ? joined + doc.LineEnding : joined;
    }

    public static string FormatQuestionPreview(NvramDocument doc, NvramQuestion q)
    {
        var start = Math.Max(0, q.StartLineIndex);
        var end = Math.Min(doc.RawLines.Count - 1, q.EndLineIndex);
        if (end < start)
            return string.Empty;

        var slice = new string[end - start + 1];
        for (var i = start; i <= end; i++)
        {
            slice[i - start] = doc.RawLines[i];
        }

        if (q.IsModified)
        {
            if (q.Kind == NvramQuestionKind.Options)
            {
                foreach (var opt in q.Options)
                {
                    var localIdx = opt.LineIndex - start;
                    if (localIdx >= 0 && localIdx < slice.Length)
                    {
                        slice[localIdx] = UpdateOptionLine(slice[localIdx], opt);
                    }
                }
            }
            else if (q.Kind == NvramQuestionKind.NumericOrValue && q.ValueLineIndex is int valIdx)
            {
                var localIdx = valIdx - start;
                if (localIdx >= 0 && localIdx < slice.Length)
                {
                    slice[localIdx] = UpdateValueLine(slice[localIdx], q.CurrentValue);
                }
            }
        }

        return string.Join(Environment.NewLine, slice);
    }

    public static void SaveFile(NvramDocument doc, string filePath)
    {
        var output = Serialize(doc);
        File.WriteAllText(filePath, output, doc.FileEncoding);
    }

    private static void ApplyQuestionToLines(NvramQuestion q, string[] lines)
    {
        if (q.Kind == NvramQuestionKind.Options)
        {
            foreach (var opt in q.Options)
            {
                if (opt.LineIndex < 0 || opt.LineIndex >= lines.Length)
                    continue;

                lines[opt.LineIndex] = UpdateOptionLine(lines[opt.LineIndex], opt);
            }
        }
        else if (q.Kind == NvramQuestionKind.NumericOrValue && q.ValueLineIndex is int valIdx)
        {
            if (valIdx >= 0 && valIdx < lines.Length)
            {
                lines[valIdx] = UpdateValueLine(lines[valIdx], q.CurrentValue);
            }
        }
    }

    private static string UpdateOptionLine(string line, NvramOption opt)
    {
        if (opt.IsFirstLine)
        {
            var match = FirstOptionLineRegex().Match(line);
            if (!match.Success)
                return line;

            var prefix = match.Groups["prefix"].Value;
            var rest = match.Groups["rest"].Value;
            var marker = opt.IsSelected ? "*" : string.Empty;
            return $"{prefix}{marker}{rest}";
        }
        else
        {
            var match = ContinuationOptionLineRegex().Match(line);
            if (!match.Success)
                return line;

            var lead = match.Groups["lead"].Value;
            var rest = match.Groups["rest"].Value;
            var marker = opt.IsSelected ? "*" : "=";
            return $"{lead}{marker}{rest}";
        }
    }

    private static string UpdateValueLine(string line, string newValue)
    {
        var match = ValueLineRegex().Match(line);
        if (!match.Success)
            return line;

        var prefix = match.Groups["prefix"].Value;
        var comment = match.Groups["comment"].Value;
        return $"{prefix}{newValue}{comment}";
    }
}
