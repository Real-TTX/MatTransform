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
public static class MappingSuggester
{
    public static IReadOnlyList<Suggestion> Suggest(IEnumerable<string> columns, IReadOnlyList<TargetField> fields, IReadOnlyList<VocabularyEntry> vocabulary)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(vocabulary);

        var free = columns.Select(column => (Name: column, Words: ColumnName.Of(column))).ToList();
        var found = new Dictionary<string, Suggestion>(StringComparer.Ordinal);

        foreach (var entry in vocabulary)
        {
            if (entry is SameNameEntry)
            {
                foreach (var field in fields)
                {
                    var names = new[] { ColumnName.Of(field.Name).Plain, ColumnName.Of(field.TechnicalName).Plain };
                    Take(field.Id, free.Where(column => column.Words.Plain.Length > 0 && names.Contains(column.Words.Plain)), SuggestionReason.SameName);
                }
            }
            else if (entry is WordEntry { Word: var word } wordEntry && fields.Any(field => field.Id == wordEntry.FieldId))
            {
                Take(wordEntry.FieldId, free.Where(column => Fits(word, column.Words)).OrderBy(column => column.Words.WordCount).ThenBy(column => column.Words.Plain.Length), SuggestionReason.Word, word);
            }
        }

        // the closest pair first; a column that is taken may leave another field with a single candidate
        var open = fields.Select(field => (field.Id, Words: ColumnName.Of(field.Name))).ToList();
        while (Closest() is { } pair)
        {
            Take(pair.Field, free.Where(column => column.Name == pair.Column), SuggestionReason.SimilarName);
        }

        return [.. fields.Where(field => found.ContainsKey(field.Id)).Select(field => found[field.Id])];

        (string Field, string Column)? Closest()
        {
            (string Field, string Column)? closest = null;
            var least = int.MaxValue;
            foreach (var (id, words) in open.Where(field => !found.ContainsKey(field.Id)))
            {
                var near = free.Select(column => (column.Name, Distance: words.DistanceTo(column.Words))).Where(column => column.Distance is not null).ToList();
                var distance = near.Min(column => column.Distance) ?? int.MaxValue;
                if (distance < least && near.Count(column => column.Distance == distance) == 1)
                {
                    (closest, least) = ((id, near.Find(column => column.Distance == distance).Name), distance);
                }
            }

            return closest;
        }

        void Take(string field, IEnumerable<(string Name, ColumnName Words)> candidates, SuggestionReason reason, string? word = null)
        {
            if (found.ContainsKey(field) || candidates.Select(candidate => candidate.Name).FirstOrDefault() is not { } column)
            {
                return;
            }

            found.Add(field, new Suggestion(field, column, reason, word));
            free.RemoveAll(candidate => candidate.Name == column);
        }
    }

    /// <summary>EK* fits "EK netto" and not "Projektpreis"; *preis with the star in front fits "Listenpreis".</summary>
    private static bool Fits(string word, ColumnName column)
    {
        if (!word.Contains('*', StringComparison.Ordinal))
        {
            var exact = ColumnName.Of(word).Plain;
            return exact.Length > 0 && exact == column.Plain;
        }

        var parts = word.Split('*').Select((part, place) => (Name: ColumnName.Of(part), Anywhere: place == 1 && word[0] == '*')).Where(part => part.Name.Plain.Length > 0).ToList();
        return parts.Count > 0 && parts.TrueForAll(part => column.Has(part.Name, part.Anywhere));
    }
}
