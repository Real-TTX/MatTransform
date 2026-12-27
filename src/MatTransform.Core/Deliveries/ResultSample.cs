using System.Globalization;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>The first articles of a result.</summary>
/// <param name="Fields">The ids of the fields, once for all rows.</param>
/// <param name="Rows">A value for each of them; nothing for an empty one.</param>
public sealed record ResultSample(IReadOnlyList<string> Fields, IReadOnlyList<SampleRow> Rows)
{
    public const int Most = 50;
    private const int LongestText = 500;

    public static ResultSample None { get; } = new([], []);

    public static ResultSample Of(IReadOnlyList<TargetField> fields, IEnumerable<ResultRow> rows) => new(
        [.. fields.Select(field => field.Id)],
        [.. rows.Select(row => new SampleRow(row.Number, [.. row.Values.Select(Write)]))]);

    /// <summary>The articles as the engine had them, for these fields. A field that came later is empty.</summary>
    public IReadOnlyList<ResultRow> For(IReadOnlyList<TargetField> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var places = Fields.Index().ToDictionary(field => field.Item, field => field.Index, StringComparer.Ordinal);
        return [.. Rows.Select(row => new ResultRow(new SourceRow(row.Number, []), [.. fields.Select(field => places.TryGetValue(field.Id, out var place) ? Read(row.Values[place]) : Value.Empty)], []))];
    }

    private static FoundSample? Write(Value value) => value.IsBlank ? null : new FoundSample(CleanText.Cut(value.AsText(), LongestText), value.Kind);

    private static Value Read(FoundSample? sample) => sample switch
    {
        null => Value.Empty,
        { Kind: ValueKind.Number } => Value.Of(decimal.Parse(sample.Text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        { Kind: ValueKind.Date } => Value.Of(DateTime.Parse(sample.Text, CultureInfo.InvariantCulture)),
        { Kind: ValueKind.YesNo } => Value.Of(bool.Parse(sample.Text)),
        _ => Value.Of(sample.Text),
    };
}

/// <param name="Number">The number of the row in the list.</param>
public sealed record SampleRow(int Number, IReadOnlyList<FoundSample?> Values);
