using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Targets;

/// <summary>The form of a target itself.</summary>
public sealed record TargetInput(string? Name, string? TechnicalName, string? Description);

/// <summary>The form of a field, as it was typed.</summary>
public sealed record FieldInput
{
    /// <summary>What stands between two names of <see cref="AlsoCalled"/>.</summary>
    private const char Between = ',';

    public string? Name { get; init; }
    public string? TechnicalName { get; init; }
    public FieldType Type { get; init; }
    public FieldGroup Group { get; init; }
    public string? Minimum { get; init; }
    public string? Maximum { get; init; }

    /// <summary>The words of the dictionary that lead to this field, with commas between them.</summary>
    public string? AlsoCalled { get; init; }
    public string? Description { get; init; }
    public bool Required { get; init; }

    public static bool HasLimits(FieldType type) => type is FieldType.WholeNumber or FieldType.Number or FieldType.Money;

    /// <param name="words">The words of the field.</param>
    public static FieldInput Of(FieldRow row, IEnumerable<WordRow> words, string language)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(words);
        return new FieldInput
        {
            Name = row.Field.Name,
            TechnicalName = row.Field.TechnicalName,
            Type = row.Field.Type,
            Group = row.Group,
            Minimum = EngineText.Number(language, row.Field.Minimum),
            Maximum = EngineText.Number(language, row.Field.Maximum),
            AlsoCalled = string.Join($"{Between} ", words.Where(FitsForm).Select(row => row.Word!.Word)),
            Description = row.Description,
            Required = row.Field.Required,
        };
    }

    /// <summary>A name with a comma in it has its own page only: here it would fall into two.</summary>
    internal static bool FitsForm(WordRow row) => row.Word is { } word && !word.Word.Contains(Between, StringComparison.Ordinal);

    /// <param name="language">The one in which the numbers were typed.</param>
    /// <exception cref="RuleException">Something is missing or does not fit.</exception>
    internal FieldRow Read(string key, string language)
    {
        var name = Typed.Name(Name);
        var technical = Typed.Name(TechnicalName, "Rule.TechnicalNameMissing", nameof(TechnicalName));
        var (minimum, maximum) = HasLimits(Type) ? (Typed.Number(Minimum, nameof(Minimum), language), Typed.Number(Maximum, nameof(Maximum), language)) : (null, null);
        return maximum < minimum
            ? throw new RuleException("Rule.BelowMinimum", nameof(Maximum))
            : new FieldRow(new TargetField(key, name, technical, Type) { Required = Required, Minimum = minimum, Maximum = maximum }, Group, Typed.Lines(Description, Limits.Description, nameof(Description)));
    }

    internal IReadOnlyList<string> ReadWords() => [.. (AlsoCalled ?? "").Split([Between, '\n']).Where(word => !string.IsNullOrWhiteSpace(word)).Select(word => WordInput.ReadWord(word, nameof(AlsoCalled))).DistinctBy(Common.NameKey.Of)];
}

/// <summary>The form of a word: a column that is called so belongs to the field.</summary>
/// <param name="Field">The key of the field.</param>
public sealed record WordInput(string? Column, string? Field)
{
    /// <summary>Without a letter or a digit it would fit every column or none.</summary>
    /// <exception cref="RuleException">There is none, or it is too long.</exception>
    internal static string ReadWord(string? typed, string field) =>
        Typed.Line(typed, Limits.Word, field) is { } word && word.Any(char.IsLetterOrDigit) ? word : throw new RuleException("Rule.WordMissing", field);
}
