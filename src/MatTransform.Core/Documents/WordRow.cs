using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Documents;

/// <summary>An entry of the dictionary.</summary>
/// <param name="LearnedFrom">The supplier whose list has taught it; nothing when somebody has typed it.</param>
public sealed record WordRow(string Key, VocabularyEntry Entry, string? LearnedFrom = null)
{
    /// <summary>The column and its field; nothing for the entry that holds for all fields.</summary>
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
}
