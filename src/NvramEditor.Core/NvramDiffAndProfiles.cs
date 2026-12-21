using System.Text.Json;
using System.Text.Json.Serialization;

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
        && NvramComparer.CanApply(CurrentQuestion, OtherQuestion);
}

public static class NvramComparer
{
    public static List<NvramDiffEntry> Compare(NvramDocument current, NvramDocument other)
    {
        var results = new List<NvramDiffEntry>();
        var otherByKey = GroupByKey(other);
        var otherByUniqueName = IndexUniqueNames(other);
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var matchedOther = new HashSet<NvramQuestion>();

        foreach (var cq in current.Questions)
        {
            // Dumps can repeat a question with the same key. The nth one here pairs with the nth one there.
            var occurrence = seen.GetValueOrDefault(cq.UniqueKey);
            seen[cq.UniqueKey] = occurrence + 1;

            NvramQuestion? oq = null;
            if (otherByKey.TryGetValue(cq.UniqueKey, out var sameKey))
                oq = occurrence < sameKey.Count ? sameKey[occurrence] : null;
            else if (!cq.HasDuplicateName)
                oq = otherByUniqueName.GetValueOrDefault(cq.SetupQuestion);

            if (oq is null)
            {
                results.Add(new NvramDiffEntry(
                    cq.SetupQuestion, cq.Token, cq.Offset,
                    cq.CurrentDisplayValue, "(missing)",
                    NvramDiffStatus.OnlyInCurrent, cq, null));
                continue;
            }

            matchedOther.Add(oq);
            var sameNumber = cq.Kind == NvramQuestionKind.NumericOrValue
                && oq.Kind == NvramQuestionKind.NumericOrValue
                && NvramQuestion.SameNumber(cq.CurrentValue, oq.CurrentValue);
            if (!sameNumber && !string.Equals(cq.CurrentDisplayValue, oq.CurrentDisplayValue, StringComparison.Ordinal))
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
                    "(missing)", oq.CurrentDisplayValue,
                    NvramDiffStatus.OnlyInOther, null, oq));
            }
        }

        return results;
    }

    internal static bool CanApply(NvramQuestion target, NvramQuestion source)
    {
        if (target.Kind != source.Kind)
            return false;

        return target.Kind switch
        {
            NvramQuestionKind.Options =>
                source.SelectedOption is { } selected && target.MatchOption(selected.Code, selected.Label) is not null,
            NvramQuestionKind.NumericOrValue => target.IsAcceptable(target.MatchBrackets(source.CurrentValue)),
            _ => false
        };
    }

    /// <summary>Returns false and leaves the target unchanged when the value does not fit it.</summary>
    public static bool TryApplyValueFrom(NvramQuestion target, NvramQuestion source)
    {
        if (!CanApply(target, source))
            return false;

        if (target.Kind == NvramQuestionKind.Options)
            target.Select(target.MatchOption(source.SelectedOption!.Code, source.SelectedOption.Label)!);
        else
            target.CurrentValue = target.MatchBrackets(source.CurrentValue);
        return true;
    }

    internal static Dictionary<string, List<NvramQuestion>> GroupByKey(NvramDocument doc) =>
        doc.Questions
            .GroupBy(q => q.UniqueKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<string, NvramQuestion> IndexUniqueNames(NvramDocument doc) =>
        doc.Questions
            .Where(q => !q.HasDuplicateName && q.SetupQuestion.Length > 0)
            .ToDictionary(q => q.SetupQuestion, StringComparer.OrdinalIgnoreCase);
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

    /// <summary>1-based position among questions with the same key. Null when the key was unique or the profile is old.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Occurrence { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OccurrenceCount { get; set; }

    /// <summary>The source file had several questions with this name, so a match by name alone is unsafe.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasDuplicateName { get; set; }
}

public sealed class NvramTweakProfile
{
    public const int SupportedFormatVersion = 1;

    public int FormatVersion { get; set; } = SupportedFormatVersion;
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

        var byKey = NvramComparer.GroupByKey(doc);

        foreach (var q in sourceQuestions)
        {
            var entry = new NvramTweakEntry
            {
                SetupQuestion = q.SetupQuestion,
                Token = q.Token,
                Offset = q.Offset,
                Kind = q.Kind.ToString(),
                OriginalDisplayValue = q.OriginalDisplayValue,
                HasDuplicateName = q.HasDuplicateName
            };

            if (q.Kind == NvramQuestionKind.Options)
            {
                if (q.SelectedOption is not { } selected) continue;
                entry.OptionCode = selected.Code;
                entry.OptionLabel = selected.Label;
            }
            else
            {
                entry.Value = q.CurrentValue;
            }

            var sameKey = byKey[q.UniqueKey];
            if (sameKey.Count > 1)
            {
                entry.Occurrence = sameKey.IndexOf(q) + 1;
                entry.OccurrenceCount = sameKey.Count;
            }

            profile.Entries.Add(entry);
        }

        return profile;
    }

    public static string SerializeProfile(NvramTweakProfile profile) =>
        JsonSerializer.Serialize(profile, JsonOptions);

    /// <exception cref="InvalidDataException">The text is not a usable profile.</exception>
    public static NvramTweakProfile DeserializeProfile(string json)
    {
        NvramTweakProfile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<NvramTweakProfile>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"This is not a valid tweak profile: {ex.Message}", ex);
        }

        if (profile?.Entries is null)
            throw new InvalidDataException("This tweak profile has no list of entries.");
        if (profile.FormatVersion != NvramTweakProfile.SupportedFormatVersion)
            throw new InvalidDataException($"Tweak profile format version {profile.FormatVersion} is not supported.");

        profile.Name ??= string.Empty;
        for (var i = 0; i < profile.Entries.Count; i++)
        {
            if (profile.Entries[i] is not { SetupQuestion: not null, Token: not null, Offset: not null, Kind: not null })
                throw new InvalidDataException($"Tweak profile entry {i + 1} is empty or has missing fields.");
        }

        return profile;
    }

    public static ProfileApplyResult ApplyProfile(NvramDocument doc, NvramTweakProfile profile)
    {
        var byKey = NvramComparer.GroupByKey(doc);
        var byUniqueName = NvramComparer.IndexUniqueNames(doc);

        // Old profiles carry no duplicate flag, but two keys under one name prove the source had duplicates.
        var ambiguousNames = profile.Entries
            .GroupBy(e => e.SetupQuestion, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Any(e => e.HasDuplicateName) || g.Select(KeyOf).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var applied = 0;
        var unchanged = 0;
        var skipped = 0;
        var messages = new List<string>();

        void Skip(NvramTweakEntry entry, string reason)
        {
            skipped++;
            messages.Add($"[Skipped] '{entry.SetupQuestion}' (Token={entry.Token}, Offset={entry.Offset}): {reason}");
        }

        foreach (var entry in profile.Entries)
        {
            NvramQuestion? target = null;
            var via = string.Empty;

            if (byKey.TryGetValue(KeyOf(entry), out var sameKey))
            {
                if (sameKey.Count != (entry.OccurrenceCount ?? 1))
                {
                    Skip(entry, $"this file has {sameKey.Count} identical questions, so the right one is unclear.");
                    continue;
                }
                target = sameKey.ElementAtOrDefault((entry.Occurrence ?? 1) - 1);
            }
            else if (!ambiguousNames.Contains(entry.SetupQuestion))
            {
                target = byUniqueName.GetValueOrDefault(entry.SetupQuestion);
                via = " (matched by name)";
            }

            if (target is null)
            {
                Skip(entry, "not found.");
                continue;
            }

            if (!string.Equals(entry.Kind, target.Kind.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                Skip(entry, "setting kind mismatch.");
                continue;
            }

            if (target.Kind == NvramQuestionKind.Options)
            {
                var match = target.MatchOption(entry.OptionCode, entry.OptionLabel);
                if (match is null)
                {
                    Skip(entry, $"option [{entry.OptionCode}] {entry.OptionLabel} not found.");
                    continue;
                }

                if (ReferenceEquals(match, target.SelectedOption))
                {
                    unchanged++;
                    continue;
                }

                target.Select(match);
            }
            else if (target.Kind == NvramQuestionKind.NumericOrValue && entry.Value is not null)
            {
                var value = target.MatchBrackets(entry.Value);
                if (string.Equals(target.CurrentValue, value, StringComparison.Ordinal) ||
                    NvramQuestion.SameNumber(target.CurrentValue, value))
                {
                    unchanged++;
                    continue;
                }

                if (!target.IsAcceptable(value))
                {
                    Skip(entry, $"value rejected. {target.Validate(value).WarningText}");
                    continue;
                }

                target.CurrentValue = value;
            }
            else
            {
                Skip(entry, "no value to apply.");
                continue;
            }

            applied++;
            messages.Add($"[Applied] '{target.SetupQuestion}' → {target.CurrentDisplayValue}{via}");
        }

        return new ProfileApplyResult(applied, unchanged, skipped, messages);
    }

    private static string KeyOf(NvramTweakEntry entry) => $"{entry.SetupQuestion}|{entry.Token}|{entry.Offset}";
}
