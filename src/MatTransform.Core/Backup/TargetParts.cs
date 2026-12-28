using MatTransform.Core.Common;
using MatTransform.Core.Documents;

namespace MatTransform.Core.Backup;

/// <summary>Puts the parts of a target from a backup together with those that are here.</summary>
internal static class TargetParts
{
    /// <summary>The fields by their keys.</summary>
    /// <exception cref="RuleException">There would be two with the same name, or too many.</exception>
    public static FieldList Merge(BackupTarget file, BackupTarget? here)
    {
        if (here is null)
        {
            return file.Fields;
        }

        var added = here.Fields.Rows.Where(row => file.Fields.Find(row.Field.Id) is null).ToList();
        foreach (var name in new Func<FieldRow, string>[] { row => row.Field.Name, row => row.Field.TechnicalName })
        {
            var taken = file.Fields.Rows.Select(row => NameKey.Of(name(row))).ToHashSet(StringComparer.Ordinal);
            if (added.Find(row => taken.Contains(NameKey.Of(name(row)))) is { } same)
            {
                throw new RuleException("Rule.RestoreField", null, name(same), here.Name);
            }
        }

        var rows = Together.Of(file.Fields.Rows, here.Fields.Rows, row => row.Field.Id).OrderBy(row => row.Group).ToList();
        if (rows.Count > Limits.FieldsOfATarget)
        {
            throw new RuleException("Rule.TooManyFields", null, Limits.FieldsOfATarget);
        }

        var there = rows.Select(row => row.Field.Id).ToHashSet(StringComparer.Ordinal);
        var gone = file.Fields.Gone.ExceptBy(here.Fields.Gone.Select(one => one.Id), one => one.Id).Concat(here.Fields.Gone).Where(one => !there.Contains(one.Id));
        return new FieldList(rows) { Gone = [.. gone.TakeLast(Limits.FieldsOfATarget)] };
    }

    /// <summary>The words by what they say: whichever key it has, a word stands in a dictionary only once. One that says something else in the backup says that from now on.</summary>
    /// <param name="suppliers">What the suppliers of the backup are called here.</param>
    /// <exception cref="RuleException">There would be too many.</exception>
    public static WordList Merge(WordList file, WordList here, IReadOnlyDictionary<string, string> suppliers)
    {
        var known = here.Rows.ToDictionary(KeyOf, StringComparer.Ordinal);
        var keys = here.Rows.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
        var rows = Together.Of(file.Rows.Select(Taken), here.Rows, KeyOf);
        return rows.Count <= Limits.WordsOfATarget ? new WordList(rows) : throw new RuleException("Rule.TooManyWords", null, Limits.WordsOfATarget);

        WordRow Taken(WordRow row)
        {
            if (known.TryGetValue(KeyOf(row), out var mine))
            {
                return mine.Word?.FieldId == row.Word?.FieldId ? mine : mine with { Entry = row.Entry, Delivery = null };
            }

            var key = keys.Add(row.Key) ? row.Key : EngineJson.HashOf(KeyOf(row))[..Keys.Longest];
            return row with { Key = key, Delivery = null, LearnedFrom = row.LearnedFrom is { } from ? suppliers.GetValueOrDefault(from, from) : null };
        }
    }

    /// <summary>What tells a word apart from the others. The entry for equal names has none.</summary>
    public static string KeyOf(WordRow row) => row.Word is { } word ? NameKey.Of(word.Word) : "";

    /// <exception cref="RuleException">There would be too many.</exception>
    public static RestoredOutputs Outputs(BackupTarget file, BackupContent all)
    {
        var elsewhere = all.Targets.Where(one => one.Key != file.Key).SelectMany(one => one.Outputs).Select(output => output.Key).ToHashSet(StringComparer.Ordinal);
        if (file.Outputs.FirstOrDefault(output => elsewhere.Contains(output.Key)) is { } moved)
        {
            throw new RuleException("Rule.RestoreOutput", null, moved.Name);
        }

        var here = all.Targets.FirstOrDefault(one => one.Key == file.Key)?.Outputs ?? [];
        var names = FreeNames.Of(file.Outputs.Select(one => (one.Key, one.Name)), here.ExceptBy(file.Outputs.Select(one => one.Key), one => one.Key).Select(one => one.Name));
        var rows = Together.Of(file.Outputs.Select(output => output with { Name = names[output.Key] }), here, output => output.Key);
        if (rows.Count > Limits.OutputsOfATarget)
        {
            throw new RuleException("Rule.TooManyOutputs", null, Limits.OutputsOfATarget);
        }

        var known = here.ToDictionary(one => one.Key, StringComparer.Ordinal);
        return new RestoredOutputs(file.Key, [.. rows.Select(output => new Restored<BackupOutput>(output, known.GetValueOrDefault(output.Key), known.GetValueOrDefault(output.Key) is not { } before || !Together.AreSame(before, output)))],
            !rows.Select(output => output.Key).Where(known.ContainsKey).SequenceEqual(here.Select(output => output.Key)));
    }
}
