using System.IO;
using System.Text;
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

        var joined = string.Join(doc.LineEnding, lines);
        return doc.HasTrailingNewline ? joined + doc.LineEnding : joined;
    }

    public static void SaveFile(NvramDocument doc, string filePath)
    {
        var output = Serialize(doc);
        File.WriteAllText(filePath, output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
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
