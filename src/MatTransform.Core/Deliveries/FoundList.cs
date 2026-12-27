using MatTransform.Core.Documents;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>The list in a file as MatTransform has found it by itself.</summary>
/// <param name="IsOnly">There is nothing else to choose in the file.</param>
/// <param name="Columns">The first of them.</param>
/// <param name="List">The sheet, or the path of the list in JSON and XML: what <see cref="ReadOptions.List"/> takes. With it the next file of the same kind is read at the same place. A CSV has none.</param>
public sealed record FoundList(bool IsOnly, IReadOnlyList<FoundColumn> Columns, string? List = null)
{
    private const int SampleLength = 60;

    public static FoundList Of(SourceTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var columns = table.Columns.Take(Limits.Columns).Select(column => new FoundColumn(column.Name, column.Filled, [.. column.SampleValues.Select(sample => Sample(sample, table.Kind))]));
        return new FoundList(table.Lists.Count < 2, [.. columns], table.List);
    }

    private static FoundSample Sample(Value value, FileKind kind)
    {
        var text = value.AsText();
        return new FoundSample(CleanText.Cut(kind == FileKind.Json && value.Kind == ValueKind.Text ? NestedJson.Line(text) : text, SampleLength), value.Kind);
    }
}

/// <param name="Name">Never cut: later files are compared with it.</param>
/// <param name="Filled">In how many rows something stands in this column.</param>
/// <param name="Samples">The first different values.</param>
public sealed record FoundColumn(string Name, int Filled, IReadOnlyList<FoundSample> Samples);

/// <param name="Text">A number with a point, a date with the year in front: every language writes them in its own way when they are shown.</param>
/// <param name="Kind">What the file says it is. In a CSV everything is a text.</param>
public sealed record FoundSample(string Text, ValueKind Kind = ValueKind.Text);
