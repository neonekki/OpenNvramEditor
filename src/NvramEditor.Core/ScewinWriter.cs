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

    [GeneratedRegex(@"^(?<prefix>Value\s*=\s*)(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex ValueLineRegex();

    public static string Serialize(NvramDocument doc)
    {
        var lines = doc.RawLines.ToArray();
        foreach (var q in doc.Questions)
            ApplyQuestionToLines(doc, q, lines, 0);

        var output = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
            output.Append(lines[i]).Append(doc.LineEndings[i]);
        return output.ToString();
    }

    public static string FormatQuestionPreview(NvramDocument doc, NvramQuestion q)
    {
        var lines = doc.RawLines.GetRange(q.StartLineIndex, q.EndLineIndex - q.StartLineIndex + 1);
        ApplyQuestionToLines(doc, q, lines, q.StartLineIndex);
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Writes to a temp file in the same folder and then swaps it in, so a crash never truncates the target.</summary>
    public static void SaveFile(NvramDocument doc, string filePath)
    {
        foreach (var q in doc.Questions)
        {
            if (q.Kind == NvramQuestionKind.NumericOrValue && q.IsModified && q.FindUnsafeText(q.CurrentValue) is string problem)
                throw new InvalidDataException($"'{q.SetupQuestion}' cannot be saved. {problem}");
        }

        var bytes = ToStrict(doc.FileEncoding).GetBytes(Serialize(doc));

        var target = Path.GetFullPath(filePath);
        // Replacing a symbolic link would leave the real file unchanged.
        if (File.Exists(target))
            target = File.ResolveLinkTarget(target, returnFinalTarget: true)?.FullName ?? target;
        var temp = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(doc.FileEncoding.GetPreamble());
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(target))
                File.Replace(temp, target, destinationBackupFileName: null, ignoreMetadataErrors: true);
            else
                File.Move(temp, target);
        }
        catch
        {
            // Keep the original error when the cleanup fails too.
            try { File.Delete(temp); } catch { }
            throw;
        }
    }

    /// <summary>Same encoding, but it throws instead of writing '?' for characters it cannot store.</summary>
    internal static Encoding ToStrict(Encoding encoding)
    {
        var strict = (Encoding)encoding.Clone();
        strict.EncoderFallback = EncoderFallback.ExceptionFallback;
        return strict;
    }

    /// <summary>Updates only the changed lines. <paramref name="lines"/> starts at line <paramref name="firstLine"/> of the document.</summary>
    internal static void ApplyQuestionToLines(NvramDocument doc, NvramQuestion q, IList<string> lines, int firstLine)
    {
        if (!q.IsModified)
            return;

        if (q.Kind == NvramQuestionKind.Options)
        {
            var unselectedMarker = FindUnselectedMarker(doc, q);
            foreach (var opt in q.Options.Where(o => o.IsSelected != o.OriginalIsSelected))
                lines[opt.LineIndex - firstLine] = UpdateOptionLine(lines[opt.LineIndex - firstLine], opt, unselectedMarker);
        }
        else if (q.ValueLineIndex is int valueLine)
        {
            lines[valueLine - firstLine] = UpdateValueLine(lines[valueLine - firstLine], q.CurrentValue);
        }
    }

    // Dumps write unselected options as "[01]" or "=[01]". Copy what this question uses, else what the file uses.
    private static string FindUnselectedMarker(NvramDocument doc, NvramQuestion q)
    {
        var sample = q.Options.Concat(doc.Questions.SelectMany(x => x.Options))
            .FirstOrDefault(o => !o.IsFirstLine && !o.OriginalIsSelected);
        return sample is null
            ? string.Empty
            : ContinuationOptionLineRegex().Match(doc.RawLines[sample.LineIndex]).Groups["marker"].Value;
    }

    private static string UpdateOptionLine(string line, NvramOption opt, string unselectedMarker)
    {
        if (opt.IsFirstLine)
        {
            var first = FirstOptionLineRegex().Match(line);
            return $"{first.Groups["prefix"].Value}{(opt.IsSelected ? "*" : "")}{first.Groups["rest"].Value}";
        }

        var match = ContinuationOptionLineRegex().Match(line);
        return $"{match.Groups["lead"].Value}{(opt.IsSelected ? "*" : unselectedMarker)}{match.Groups["rest"].Value}";
    }

    private static string UpdateValueLine(string line, string newValue)
    {
        var match = ValueLineRegex().Match(line);
        var tail = ScewinParser.TrailingCommentRegex().Match(match.Groups["rest"].Value).Groups["tail"].Value;
        // Without a space the parser would read the comment as part of the value.
        if (tail.StartsWith("//", StringComparison.Ordinal))
            tail = "\t" + tail;
        return $"{match.Groups["prefix"].Value}{newValue}{tail}";
    }
}
