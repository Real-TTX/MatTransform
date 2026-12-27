using System.Text.RegularExpressions;
using MatTransform.Engine.Reading;

namespace MatTransform.Engine.Mapping;

public enum SuggestionReason
{
    /// <summary>A word of the dictionary fits.</summary>
    Word,
    SameName,
    SimilarName,
}

/// <param name="Word">The entry of the dictionary that fitted.</param>
public sealed record Suggestion(string FieldId, string Column, SuggestionReason Reason, string? Word = null);

/// <summary>
/// Proposes which column belongs to which field: first by the dictionary, then by similar names. A column is proposed once and only when there is a reason;
/// a field without one stays open, and so does one with several columns that fit equally well. Nothing is ever filled in silently.
/// </summary>
public static partial class MappingSuggester
{
    public static IReadOnlyList<Suggestion> Suggest(IEnumerable<string> columns, IReadOnlyList<TargetField> fields, IReadOnlyList<VocabularyEntry> vocabulary)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(vocabulary);

        var names = fields.DistinctBy(field => field.Id).ToDictionary(field => field.Id, field => new[] { ColumnName.Of(field.Name), ColumnName.Of(field.TechnicalName) }, StringComparer.Ordinal);
        var all = columns.ToList();
        var free = all.Where(column => !IsOneOfMany(column, all)).Select(column => (Name: column, Words: ColumnName.Of(column))).ToList();
        var hasDiscount = free.Exists(column => column.Words.IsDiscount);
        var found = new Dictionary<string, Suggestion>(StringComparer.Ordinal);

        foreach (var entry in vocabulary)
        {
            if (entry is SameNameEntry)
            {
                foreach (var field in fields)
                {
                    Take(field.Id, SameName(field.Name, names[field.Id]), SuggestionReason.SameName);
                }
            }
            else if (entry is WordEntry { Word: var word } wordEntry && names.ContainsKey(wordEntry.FieldId))
            {
                Take(wordEntry.FieldId, word.Contains('*', StringComparison.Ordinal) ? ByPattern(word) : SameName(word, ColumnName.Of(word)), SuggestionReason.Word, word);
            }
        }

        // the closest pair first; a column that is taken may leave another field with a single candidate
        while (Closest() is { } pair)
        {
            Take(pair.Field, pair.Column, SuggestionReason.SimilarName);
        }

        return [.. fields.Where(field => found.ContainsKey(field.Id)).Select(field => found[field.Id])];

        (string Field, string Column)? Closest()
        {
            (string Field, string Column)? closest = null;
            var least = int.MaxValue;
            foreach (var (id, words) in names.Where(field => !found.ContainsKey(field.Key)))
            {
                var near = free.Where(column => !words[0].Contradicts(column.Words) && !(hasDiscount && column.Words.LacksNet(words[0])))
                    .Select(column => (column.Name, Distance: words.Min(name => name.DistanceTo(column.Words)))).Where(column => column.Distance is not null).ToList();
                var distance = near.Min(column => column.Distance) ?? int.MaxValue;
                if (distance < least && near.Count(column => column.Distance == distance) == 1)
                {
                    (closest, least) = ((id, near.Find(column => column.Distance == distance).Name), distance);
                }
            }

            return closest;
        }

        // "Price $" and "Price €" are both called Price, so only the one that is written like the name counts
        string? SameName(string name, params ColumnName[] words)
        {
            var same = free.Where(column => Array.Exists(words, word => word.Plain.Length > 0 && word.Plain == column.Words.Plain) && !words[0].Contradicts(column.Words)).ToList();
            same = same.Count > 1 ? same.FindAll(column => words[0].HasSameSigns(column.Words)) : same;
            same = same.Count > 1 ? same.FindAll(column => string.Equals(column.Name, name, StringComparison.OrdinalIgnoreCase)) : same;
            return same.Count == 1 ? same[0].Name : null;
        }

        // whole words first, then the shorter name; Bezeichnung 1 is before Bezeichnung 2, but nobody knows whether "EK alt" or "EK netto" is meant
        string? ByPattern(string pattern)
        {
            var parts = pattern.Split('*').Select((part, place) => (Name: ColumnName.Of(part), Anywhere: place == 1 && pattern[0] == '*')).Where(part => part.Name.Plain.Length > 0).ToList();
            var best = free.Where(column => parts.Count > 0 && parts.TrueForAll(part => column.Words.Has(part.Name, part.Anywhere)))
                .GroupBy(column => (Rank: parts.Max(part => column.Words.RankOf(part.Name, part.Anywhere)), column.Words.WordCount))
                .MinBy(group => group.Key)?.ToList() ?? [];
            var numbered = best.DistinctBy(column => column.Words.WithoutNumbers).Count() == 1 && best.DistinctBy(column => column.Words.Numbers).Count() == best.Count;
            return numbered ? best.MinBy(column => column.Words.Numbers).Name : null;
        }

        void Take(string field, string? column, SuggestionReason reason, string? word = null)
        {
            if (column is null || found.ContainsKey(field))
            {
                return;
            }

            found.Add(field, new Suggestion(field, column, reason, word));
            free.RemoveAll(candidate => candidate.Name == column);
        }
    }

    /// <summary>The EAN of the first of three variants is not the one of the article: <c>variants / ean</c> beside <c>variants_2 / ean</c>.</summary>
    private static bool IsOneOfMany(string column, List<string> all)
    {
        for (var end = column.IndexOf(ValuesInside.Between, StringComparison.Ordinal); end >= 0; end = column.IndexOf(ValuesInside.Between, end + 1, StringComparison.Ordinal))
        {
            var second = ValuesInside.Name(Counted().Replace(column[..end], string.Empty), 2) + ValuesInside.Between;
            if (all.Exists(other => other.StartsWith(second, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"_\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex Counted();
}
