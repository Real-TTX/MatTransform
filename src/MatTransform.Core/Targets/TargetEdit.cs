using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Targets;

/// <summary>Fields and dictionary of a target. Every change gives new ones and breaks off when somebody else has changed the same part since the form was opened.</summary>
public sealed record TargetEdit(FieldList Fields, WordList Words)
{
    /// <summary>What the form of a field carries along: the field with its words.</summary>
    public string SeenField(string? key) => Fields.Find(key) is { } row ? EngineJson.HashOf(new FieldForm(row, [.. Words.Of(row.Field.Id)])) : "";

    public string SeenWord(string? key) => EngineJson.HashOf(Words.Find(key));

    /// <summary>What a list carries along that can be sorted.</summary>
    public string SeenOrder(FieldGroup group) => EngineJson.HashOf(KeysOf(group));

    public string SeenOrderOfWords() => EngineJson.HashOf(Words.Rows.Select(row => row.Key));

    /// <param name="key">Nothing for a new field.</param>
    /// <param name="language">The one in which the numbers were typed.</param>
    /// <param name="xml">A file of the target is XML, where not every name may be an element.</param>
    /// <returns>The field as it is now.</returns>
    /// <exception cref="ConflictException">The field has changed or is gone.</exception>
    /// <exception cref="RuleException">Something is missing or taken.</exception>
    public (TargetEdit After, FieldRow Field) SaveField(string? key, FieldInput input, string seen, string language, bool xml)
    {
        ArgumentNullException.ThrowIfNull(input);
        Demand(SeenField(key), seen, isNew: key is null);
        var row = input.Read(key ?? Keys.New(), language);
        var others = Fields.Rows.Where(other => other.Field.Id != row.Field.Id).ToList();
        if (others.Count >= Limits.FieldsOfATarget)
        {
            throw new RuleException("Rule.TooManyFields", null, Limits.FieldsOfATarget);
        }

        DemandFree(others, row.Field.Name, field => field.Name, nameof(FieldInput.Name));
        DemandFree(others, row.Field.TechnicalName, field => field.TechnicalName, nameof(FieldInput.TechnicalName));
        if (xml && (row.Field.TechnicalName.Any(char.IsWhiteSpace) || char.IsAsciiDigit(row.Field.TechnicalName[0])))
        {
            throw new RuleException("Rule.XmlName", nameof(FieldInput.TechnicalName));
        }

        // a field that changes its group goes to the end of the new one
        var stays = Fields.Find(key)?.Group == row.Group;
        IEnumerable<FieldRow> rows = stays ? Fields.Rows.Select(other => other.Field.Id == key ? row : other) : others.Append(row);
        return (new TargetEdit(Fields with { Rows = [.. rows.OrderBy(other => other.Group)] }, WithWords(row, input.ReadWords())), row);
    }

    /// <summary>Takes the field and its words away.</summary>
    /// <exception cref="ConflictException">The field has changed or is gone.</exception>
    public TargetEdit DeleteField(string key, string seen)
    {
        Demand(SeenField(key), seen);
        var gone = new GoneField(key, Fields.Find(key)!.Field.Name);
        return new TargetEdit(new FieldList([.. Fields.Rows.Where(row => row.Field.Id != key)]) { Gone = [.. Fields.Gone.TakeLast(Limits.FieldsOfATarget - 1), gone] }, new WordList([.. Words.Rows.Where(row => row.Word?.FieldId != key)]));
    }

    /// <exception cref="ConflictException">There are other fields by now, or they stand in another order.</exception>
    public TargetEdit OrderFields(FieldGroup group, IReadOnlyList<string> keys, string seen)
    {
        Demand(SeenOrder(group), seen);
        var sorted = new Queue<FieldRow>(Sort(Fields.Rows.Where(row => row.Group == group), row => row.Field.Id, keys));
        return this with { Fields = Fields with { Rows = [.. Fields.Rows.Select(row => row.Group == group ? sorted.Dequeue() : row)] } };
    }

    /// <summary>A new word goes to the top: whoever types one wants it to win. A word that a list has taught belongs to the person who has changed it, and no list takes it away again.</summary>
    /// <param name="key">Nothing for a new word.</param>
    /// <returns>The word as it is now.</returns>
    /// <exception cref="ConflictException">The word has changed or is gone.</exception>
    /// <exception cref="NotFoundException">The entry that holds for all fields is no word: it can only be moved.</exception>
    /// <exception cref="RuleException">The word is missing or taken, or there is no such field.</exception>
    public (TargetEdit After, WordRow Word) SaveWord(string? key, WordInput input, string seen)
    {
        ArgumentNullException.ThrowIfNull(input);
        DemandWord(key);
        Demand(SeenWord(key), seen, isNew: key is null);
        var word = WordInput.ReadWord(input.Column, nameof(input.Column));
        var field = Fields.Find(input.Field) ?? throw new RuleException("Rule.FieldMissing", nameof(input.Field));
        if (Words.Rows.Any(row => row.Key != key && row.Word is { } other && NameKey.Same(other.Word, word)))
        {
            throw new RuleException("Rule.WordTaken", nameof(input.Column));
        }

        var saved = new WordRow(key ?? Keys.New(), new WordEntry(word, field.Field.Id));
        return (this with { Words = Checked(key is null ? [saved, .. Words.Rows] : [.. Words.Rows.Select(row => row.Key == key ? saved : row)]) }, saved);
    }

    /// <inheritdoc cref="SaveWord"/>
    public TargetEdit DeleteWord(string key, string seen)
    {
        DemandWord(key);
        Demand(SeenWord(key), seen);
        return this with { Words = new WordList([.. Words.Rows.Where(row => row.Key != key)]) };
    }

    /// <exception cref="ConflictException">There are other words by now, or they stand in another order.</exception>
    public TargetEdit OrderWords(IReadOnlyList<string> keys, string seen)
    {
        Demand(SeenOrderOfWords(), seen);
        return this with { Words = new WordList(Sort(Words.Rows, row => row.Key, keys)) };
    }

    /// <summary>Puts things into the order of their keys.</summary>
    /// <exception cref="ConflictException">The keys are not those of the things.</exception>
    public static IReadOnlyList<T> Sort<T>(IEnumerable<T> rows, Func<T, string> keyOf, IReadOnlyList<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var byKey = rows.ToDictionary(keyOf);
        return byKey.Count == keys.Count && keys.Distinct().All(byKey.ContainsKey) && keys.Distinct().Count() == keys.Count ? [.. keys.Select(key => byKey[key])] : throw new ConflictException();
    }

    /// <summary>Words that are no longer typed go, new ones come to the end; those that stay keep their place and where they come from.</summary>
    private WordList WithWords(FieldRow field, IReadOnlyList<string> typed)
    {
        var known = Words.Of(field.Field.Id).Select(row => row.Word!.Word).ToList();
        var added = typed.Where(word => !known.Any(other => NameKey.Same(other, word))).ToList();
        foreach (var word in added)
        {
            if (Words.Rows.FirstOrDefault(row => row.Word is { } other && NameKey.Same(other.Word, word)) is { } taken)
            {
                throw new RuleException("Rule.WordTakenBy", nameof(FieldInput.AlsoCalled), word, Fields.Find(taken.Word!.FieldId)?.Field.Name ?? "");
            }
        }

        var stay = Words.Rows.Where(row => row.Word?.FieldId != field.Field.Id || !FieldInput.FitsForm(row) || typed.Any(word => NameKey.Same(word, row.Word!.Word)));
        return Checked([.. stay, .. added.Select(word => new WordRow(Keys.New(), new WordEntry(word, field.Field.Id)))]);
    }

    private static WordList Checked(IReadOnlyList<WordRow> rows) => rows.Count <= Limits.WordsOfATarget ? new WordList(rows) : throw new RuleException("Rule.TooManyWords", null, Limits.WordsOfATarget);

    private static void DemandFree(IEnumerable<FieldRow> others, string name, Func<TargetField, string> nameOf, string field)
    {
        if (others.FirstOrDefault(other => NameKey.Same(nameOf(other.Field), name)) is { } taken)
        {
            throw new RuleException("Rule.NameTakenBy", field, taken.Field.Name);
        }
    }

    private void DemandWord(string? key)
    {
        if (Words.Find(key) is { Word: null })
        {
            throw new NotFoundException();
        }
    }

    /// <param name="isNew">A part that is not there yet has nothing to compare.</param>
    private static void Demand(string now, string seen, bool isNew = false)
    {
        if (now != seen || (now.Length == 0 && !isNew))
        {
            throw new ConflictException();
        }
    }

    private IEnumerable<string> KeysOf(FieldGroup group) => Fields.Rows.Where(row => row.Group == group).Select(row => row.Field.Id);

    private sealed record FieldForm(FieldRow Row, IReadOnlyList<WordRow> Words);
}
