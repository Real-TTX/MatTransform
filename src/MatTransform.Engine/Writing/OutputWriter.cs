using System.Globalization;
using System.Text;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Writing;

/// <param name="Rows">Rows that were written.</param>
/// <param name="ChangedCharacters">
/// Characters the file cannot hold. Windows-1252 has the closest letter in their place, Ł becomes L, or a question mark; XML has a blank where a control character stood.
/// </param>
public sealed record WriteResult(int Rows, IReadOnlyCollection<Rune> ChangedCharacters)
{
    /// <summary>Cells that got a ' in front, see <see cref="CsvFormat.GuardFormulas"/>.</summary>
    public int GuardedCells { get; init; }
}

/// <summary>Writes finished rows one at a time. Rows with an error are left out.</summary>
public static class OutputWriter
{
    /// <summary>The byte order mark at the start of a template that comes from a file. Nobody can see it.</summary>
    internal const char Mark = '\uFEFF';

    /// <param name="stream">Stays open.</param>
    /// <exception cref="OutputException">The settings do not work. Nothing was written.</exception>
    public static WriteResult Write(Stream stream, Output output, IReadOnlyList<TargetField> fields, IEnumerable<ResultRow> rows)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(rows);

        var columns = Columns(output, fields);
        if (columns.Count == 0)
        {
            throw new OutputException(OutputProblem.NoFields);
        }

        if (!DatePattern.IsValid(output.Format.DatePattern))
        {
            throw new OutputException(OutputProblem.DatePatternInvalid, output.Format.DatePattern);
        }

        if (output.Format is not CsvFormat && columns.Find(column => string.IsNullOrWhiteSpace(column.Field.TechnicalName)) is { } nameless)
        {
            throw new OutputException(OutputProblem.NameEmpty, nameless.Field.Name);
        }

        var good = rows.Where(row => !row.HeldBack);
        return output.Format switch
        {
            CsvFormat csv => CsvOutput.Write(stream, csv, columns, good),
            JsonFormat json => JsonOutput.Write(stream, json, columns, good),
            XmlFormat xml => XmlOutput.Write(stream, xml, columns, good),
            _ => throw new NotSupportedException(output.Format.GetType().Name),
        };
    }

    /// <summary>Characters that a file of this kind cannot hold, see <see cref="WriteResult.ChangedCharacters"/>.</summary>
    public static IReadOnlyList<Rune> Unknown(OutputFormat format, IEnumerable<Rune> characters) => format is CsvFormat { Encoding: OutputEncoding.Windows1252 } ? CsvOutput.Unknown(characters) : [];

    /// <summary>Required fields that the output leaves out. No error, but worth a word.</summary>
    public static IReadOnlyList<TargetField> RequiredButLeftOut(Output output, IReadOnlyList<TargetField> fields)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(fields);
        return output.AllOtherFields ? [] : [.. fields.Where(field => field.Required && !output.Fields.Contains(field.Id))];
    }

    private static List<OutputColumn> Columns(Output output, IReadOnlyList<TargetField> fields)
    {
        var all = fields.Select((field, place) => new OutputColumn(field, place)).ToList();
        var listed = output.Fields.Select(id => all.Find(column => column.Field.Id == id) ?? throw new OutputException(OutputProblem.FieldMissing, id)).ToList();
        return output.AllOtherFields ? [.. listed, .. all.Except(listed)] : listed;
    }
}

/// <param name="Place">The place of the value in <see cref="ResultRow.Values"/>.</param>
internal sealed record OutputColumn(TargetField Field, int Place)
{
    public bool IsText => Field.Type is FieldType.Text or FieldType.Gtin;

    public bool IsNumber => Field.Type is FieldType.Number or FieldType.WholeNumber or FieldType.Money;

    /// <summary>With a point; money always has two places.</summary>
    public string NumberText(Value value) => Field.Type == FieldType.Money
        ? Decimals.Round(value.Number, 2).ToString("0.00", CultureInfo.InvariantCulture)
        : Decimals.ToText(value.Number);

    /// <summary>A date in a text field has its time behind it when there is one.</summary>
    public string DateText(Value value, string? pattern) => DatePattern.Write(value.Date, pattern, withTime: Field.Type == FieldType.DateTime || (IsText && value.Date.TimeOfDay != TimeSpan.Zero));
}
