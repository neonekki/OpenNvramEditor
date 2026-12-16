using System.Text.Json;

namespace NvramEditor.Core;

public enum NvramDiffStatus
{
    Changed,
    OnlyInCurrent,
    OnlyInOther
}

public sealed record NvramDiffEntry(
    string SetupQuestion,
    string Token,
    string Offset,
    string CurrentValue,
    string OtherValue,
    NvramDiffStatus Status,
    NvramQuestion? CurrentQuestion,
    NvramQuestion? OtherQuestion)
{
    public bool CanApplyFromOther =>
        Status == NvramDiffStatus.Changed
        && CurrentQuestion is not null
        && OtherQuestion is not null
        && CurrentQuestion.Kind == OtherQuestion.Kind
        && CurrentQuestion.Kind != NvramQuestionKind.ReadOnlyOrUnknown;
}

public static class NvramComparer
{
    public static List<NvramDiffEntry> Compare(NvramDocument current, NvramDocument other)
    {
        var results = new List<NvramDiffEntry>();
        var otherByKey = new Dictionary<string, NvramQuestion>(StringComparer.OrdinalIgnoreCase);
        var otherByUniqueName = new Dictionary<string, NvramQuestion>(StringComparer.OrdinalIgnoreCase);

        foreach (var q in other.Questions)
        {
            otherByKey.TryAdd(q.UniqueKey, q);
            if (!q.HasDuplicateName)
                otherByUniqueName.TryAdd(q.SetupQuestion, q);
        }

        var matchedOther = new HashSet<NvramQuestion>();

        foreach (var cq in current.Questions)
        {
            NvramQuestion? oq = null;
            if (otherByKey.TryGetValue(cq.UniqueKey, out var exact))
            {
                oq = exact;
            }
            else if (!cq.HasDuplicateName && otherByUniqueName.TryGetValue(cq.SetupQuestion, out var byName))
            {
                oq = byName;
            }

            if (oq is null)
            {
                results.Add(new NvramDiffEntry(
                    cq.SetupQuestion, cq.Token, cq.Offset,
                    cq.CurrentDisplayValue, "—",
                    NvramDiffStatus.OnlyInCurrent, cq, null));
                continue;
            }

            matchedOther.Add(oq);
            if (!string.Equals(cq.CurrentDisplayValue, oq.CurrentDisplayValue, StringComparison.Ordinal))
            {
                results.Add(new NvramDiffEntry(
                    cq.SetupQuestion, cq.Token, cq.Offset,
                    cq.CurrentDisplayValue, oq.CurrentDisplayValue,
                    NvramDiffStatus.Changed, cq, oq));
            }
        }

        foreach (var oq in other.Questions)
        {
            if (!matchedOther.Contains(oq))
            {
                results.Add(new NvramDiffEntry(
                    oq.SetupQuestion, oq.Token, oq.Offset,
                    "—", oq.CurrentDisplayValue,
                    NvramDiffStatus.OnlyInOther, null, oq));
            }
        }

        return results;
    }

    public static bool TryApplyValueFrom(NvramQuestion target, NvramQuestion source)
    {
        if (target.Kind != source.Kind)
            return false;

        if (target.Kind == NvramQuestionKind.Options)
        {
            var srcSelected = source.Options.FirstOrDefault(o => o.IsSelected);
            if (srcSelected is null)
                return false;

            var match = target.Options.FirstOrDefault(o =>
                            string.Equals(o.Code, srcSelected.Code, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(o.Label, srcSelected.Label, StringComparison.OrdinalIgnoreCase))
                        ?? target.Options.FirstOrDefault(o =>
                            string.Equals(o.Code, srcSelected.Code, StringComparison.OrdinalIgnoreCase))
                        ?? target.Options.FirstOrDefault(o =>
                            !string.IsNullOrWhiteSpace(srcSelected.Label) &&
                            string.Equals(o.Label, srcSelected.Label, StringComparison.OrdinalIgnoreCase));

            if (match is null)
                return false;

            foreach (var opt in target.Options)
                opt.IsSelected = ReferenceEquals(opt, match);

            return true;
        }

        if (target.Kind == NvramQuestionKind.NumericOrValue)
        {
            target.CurrentValue = source.CurrentValue;
            return true;
        }

        return false;
    }
}

public sealed class NvramTweakEntry
{
    public string SetupQuestion { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public string Offset { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string? OptionCode { get; set; }
    public string? OptionLabel { get; set; }
    public string? Value { get; set; }
    public string? OriginalDisplayValue { get; set; }
}

public sealed class NvramTweakProfile
{
    public int FormatVersion { get; set; } = 1;
    public string Name { get; set; } = "BIOS Tweaks Profile";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string? SourceHiiCrc32 { get; set; }
    public string? SourceFileName { get; set; }
    public List<NvramTweakEntry> Entries { get; set; } = [];
}

public sealed record ProfileApplyResult(
    int AppliedCount,
    int UnchangedCount,
    int SkippedCount,
    IReadOnlyList<string> Messages);

public static class NvramProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static NvramTweakProfile CreateProfile(NvramDocument doc, string name, bool modifiedOnly = true)
    {
        var profile = new NvramTweakProfile
        {
            Name = name,
            CreatedUtc = DateTime.UtcNow,
            SourceHiiCrc32 = string.IsNullOrWhiteSpace(doc.HiiCrc32) ? null : doc.HiiCrc32,
            SourceFileName = string.IsNullOrWhiteSpace(doc.FilePath) ? null : Path.GetFileName(doc.FilePath)
        };

        var sourceQuestions = modifiedOnly
            ? doc.Questions.Where(q => q.IsModified)
            : doc.Questions.Where(q => q.IsDifferentFromBiosDefault);

        foreach (var q in sourceQuestions)
        {
            if (q.Kind == NvramQuestionKind.Options)
            {
                var selected = q.Options.FirstOrDefault(o => o.IsSelected);
                if (selected is null) continue;
                profile.Entries.Add(new NvramTweakEntry
                {
                    SetupQuestion = q.SetupQuestion,
                    Token = q.Token,
                    Offset = q.Offset,
                    Kind = nameof(NvramQuestionKind.Options),
                    OptionCode = selected.Code,
                    OptionLabel = selected.Label,
                    OriginalDisplayValue = q.OriginalDisplayValue
                });
            }
            else if (q.Kind == NvramQuestionKind.NumericOrValue)
            {
                profile.Entries.Add(new NvramTweakEntry
                {
                    SetupQuestion = q.SetupQuestion,
                    Token = q.Token,
                    Offset = q.Offset,
                    Kind = nameof(NvramQuestionKind.NumericOrValue),
                    Value = q.CurrentValue,
                    OriginalDisplayValue = q.OriginalDisplayValue
                });
            }
        }

        return profile;
    }

    public static string SerializeProfile(NvramTweakProfile profile) =>
        JsonSerializer.Serialize(profile, JsonOptions);

    public static NvramTweakProfile DeserializeProfile(string json) =>
        JsonSerializer.Deserialize<NvramTweakProfile>(json, JsonOptions)
        ?? throw new InvalidDataException("Invalid tweak profile JSON.");

    public static ProfileApplyResult ApplyProfile(NvramDocument doc, NvramTweakProfile profile)
    {
        var byKey = new Dictionary<string, NvramQuestion>(StringComparer.OrdinalIgnoreCase);
        var byUniqueName = new Dictionary<string, NvramQuestion>(StringComparer.OrdinalIgnoreCase);

        foreach (var q in doc.Questions)
        {
            byKey.TryAdd(q.UniqueKey, q);
            if (!q.HasDuplicateName)
                byUniqueName.TryAdd(q.SetupQuestion, q);
        }

        var applied = 0;
        var unchanged = 0;
        var skipped = 0;
        var messages = new List<string>();

        foreach (var entry in profile.Entries)
        {
            var key = $"{entry.SetupQuestion}|{entry.Token}|{entry.Offset}";
            NvramQuestion? target = null;
            var matchedByFallback = false;

            if (byKey.TryGetValue(key, out var exact))
            {
                target = exact;
            }
            else if (byUniqueName.TryGetValue(entry.SetupQuestion, out var byName))
            {
                target = byName;
                matchedByFallback = true;
            }

            if (target is null)
            {
                skipped++;
                messages.Add($"[Skipped] '{entry.SetupQuestion}' (Token={entry.Token}, Offset={entry.Offset}) not found.");
                continue;
            }

            if (target.Kind == NvramQuestionKind.Options &&
                string.Equals(entry.Kind, nameof(NvramQuestionKind.Options), StringComparison.OrdinalIgnoreCase))
            {
                var match = target.Options.FirstOrDefault(o =>
                                string.Equals(o.Code, entry.OptionCode, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(o.Label, entry.OptionLabel, StringComparison.OrdinalIgnoreCase))
                            ?? target.Options.FirstOrDefault(o =>
                                !string.IsNullOrWhiteSpace(entry.OptionLabel) &&
                                string.Equals(o.Label, entry.OptionLabel, StringComparison.OrdinalIgnoreCase))
                            ?? target.Options.FirstOrDefault(o =>
                                string.Equals(o.Code, entry.OptionCode, StringComparison.OrdinalIgnoreCase));

                if (match is null)
                {
                    skipped++;
                    messages.Add($"[Skipped] '{entry.SetupQuestion}': option [{entry.OptionCode}] {entry.OptionLabel} not found.");
                    continue;
                }

                if (match.IsSelected)
                {
                    unchanged++;
                    continue;
                }

                foreach (var opt in target.Options)
                    opt.IsSelected = ReferenceEquals(opt, match);

                applied++;
                var via = matchedByFallback ? " (matched by name)" : string.Empty;
                messages.Add($"[Applied] '{target.SetupQuestion}' → {match.DisplayText}{via}");
            }
            else if (target.Kind == NvramQuestionKind.NumericOrValue &&
                     string.Equals(entry.Kind, nameof(NvramQuestionKind.NumericOrValue), StringComparison.OrdinalIgnoreCase) &&
                     entry.Value is not null)
            {
                if (string.Equals(target.CurrentValue, entry.Value, StringComparison.Ordinal))
                {
                    unchanged++;
                    continue;
                }

                target.CurrentValue = entry.Value;
                applied++;
                var via = matchedByFallback ? " (matched by name)" : string.Empty;
                messages.Add($"[Applied] '{target.SetupQuestion}' → {entry.Value}{via}");
            }
            else
            {
                skipped++;
                messages.Add($"[Skipped] '{entry.SetupQuestion}': setting kind mismatch.");
            }
        }

        return new ProfileApplyResult(applied, unchanged, skipped, messages);
    }
}
