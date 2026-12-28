using System.Text.Json.Serialization;
using MatTransform.Core.Common;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;

namespace MatTransform.Core.Documents;

/// <summary>An entry of the dictionary.</summary>
/// <param name="LearnedFrom">The supplier whose list has taught it; nothing when somebody has typed it.</param>
/// <param name="Delivery">The list that has taught it. When that turns out to be the list of somebody else the word goes too.</param>
public sealed record WordRow(string Key, VocabularyEntry Entry, string? LearnedFrom = null, long? Delivery = null)
{
    /// <summary>The column and its field; nothing for the entry that holds for all fields.</summary>
    [JsonIgnore]
    public WordEntry? Word => Entry as WordEntry;
}

/// <summary>The dictionary of a target. The upper entry wins.</summary>
public sealed record WordList(IReadOnlyList<WordRow> Rows)
{
    /// <summary>Every dictionary has the entry for a column that is called like its field.</summary>
    public const string SameName = "samename";

    public static WordList New { get; } = new([new WordRow(SameName, new SameNameEntry())]);

    public WordRow? Find(string? key) => Rows.FirstOrDefault(row => row.Key == key);

    public IEnumerable<WordRow> Of(string field) => Rows.Where(row => row.Word?.FieldId == field);

    /// <summary>The dictionary with a word that a list has taught. It comes last: what is called "UVP" at one supplier takes nothing away from the field UVP of the next one.</summary>
    /// <returns>Nothing when it cannot be a word: it is known already, made up for a column without a name, too long, or a star in it would make a pattern of it.</returns>
    public WordList? Learn(string column, string field, string supplier, long delivery)
    {
        ArgumentNullException.ThrowIfNull(column);
        var word = column.Trim();
        return word.Length is 0 or > Limits.Word || word.Contains('*', StringComparison.Ordinal) || MadeUpName.Of(word) is not null || Rows.Count >= Limits.WordsOfATarget || Rows.Any(row => row.Word is { } other && NameKey.Same(other.Word, word))
            ? null : new WordList([.. Rows, new WordRow(Keys.New(), new WordEntry(word, field), supplier, delivery)]);
    }

    /// <summary>For a file: whoever reads it has other deliveries.</summary>
    public WordList WithoutDeliveries() => new([.. Rows.Select(row => row with { Delivery = null })]);

    /// <summary>Words out of a file, and here the same ones know which list has taught them.</summary>
    public WordList WithDeliveriesOf(WordList here)
    {
        ArgumentNullException.ThrowIfNull(here);
        return new([.. Rows.Select(row => row with { Delivery = here.Find(row.Key) is { } known && known.Entry.Equals(row.Entry) ? known.Delivery : null })]);
    }
}
