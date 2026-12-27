using System.Globalization;
using System.Text;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Deliveries;

/// <summary>The rows with an error as a table: the number, why, and the cells as they stand in the list. With it somebody can put the list right or ask the supplier.</summary>
public sealed class HeldBackCsv : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly string _language;
    private readonly char _separator;
    private readonly Dictionary<string, string> _fields;

    /// <param name="target">Stays open.</param>
    public HeldBackCsv(Stream target, string language, IReadOnlyList<SourceColumn> columns, IReadOnlyList<TargetField> fields)
    {
        ArgumentNullException.ThrowIfNull(columns);
        (_language, _separator) = (language, SpreadsheetCell.SeparatorOf(language));
        _fields = fields.ToDictionary(field => field.Id, field => field.Name, StringComparer.Ordinal);
        _writer = new StreamWriter(target, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true); // with the mark by which a spreadsheet knows the letters
        Write([TextCatalog.Get(language, "HeldBack.Row"), TextCatalog.Get(language, "HeldBack.Why"), .. columns.Select(column => column.Name)]);
    }

    /// <summary>A name that says whose rows these are, and that no output has at the same time.</summary>
    public static string NameFor(string supplier, string language, DateTime now) => FileNames.Build("{lieferant} {datum} " + TextCatalog.Get(language, "HeldBack.File"), "", supplier, now, ".csv");

    /// <summary>How many rows there are.</summary>
    public int Rows { get; private set; }

    /// <param name="original">The row as the file has it.</param>
    /// <param name="result">What became of it.</param>
    public void Add(SourceRow original, ResultRow result)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(result);
        Rows++;
        var why = HeldReason.Of(result).Select(reason => reason.Text(_language, _fields)).Distinct();
        Write([original.Number.ToString(CultureInfo.InvariantCulture), string.Join(" / ", why), .. original.Cells.Select(TextOf)]);
    }

    public void Dispose() => _writer.Dispose();

    /// <summary>A number or a date of a workbook is written the way the person writes it, so that the spreadsheet takes it for one again.</summary>
    private string TextOf(Value value) => value.Kind switch
    {
        ValueKind.Number => EngineText.Number(_language, value.Number)!,
        ValueKind.Date or ValueKind.YesNo => EngineText.Of(_language, value),
        _ => value.AsText(),
    };

    private void Write(IEnumerable<string> cells)
    {
        _writer.Write(string.Join(_separator, cells.Select(cell => SpreadsheetCell.Write(cell, _separator))));
        _writer.Write("\r\n");
    }
}
