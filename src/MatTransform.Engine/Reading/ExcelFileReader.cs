using System.Globalization;
using System.Security.Cryptography;
using ExcelDataReader;
using ExcelDataReader.Exceptions;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

internal sealed class ExcelFileReader : RawReader
{
    private static readonly Dictionary<(int Row, int Column), string> None = [];

    private readonly Stream _stream;
    private readonly int _sheet;
    private readonly IReadOnlyDictionary<(int Row, int Column), string> _misread;
    private readonly IReadOnlyList<int>? _widths;

    public ExcelFileReader(Stream stream, ReadOptions options, CancellationToken stop)
    {
        _stream = stream;
        TextDecoding.Prepare();
        var sheets = new List<(string Name, bool Hidden, int Rows, bool Filled, IReadOnlyList<int>? Widths)>();
        using (var reader = Open())
        {
            do
            {
                var filled = false;
                var widths = reader.FieldCount > RowWidths.Wide ? RowWidths.Find(stream, reader.Name) : null;
                while (!filled && Guard(reader.Read))
                {
                    stop.ThrowIfCancellationRequested();
                    filled = !new RawRow(0, Cells(reader, widths, None)).IsBlank;
                }

                sheets.Add((reader.Name, !string.Equals(reader.VisibleState, "visible", StringComparison.OrdinalIgnoreCase), reader.RowCount, filled, widths));
            }
            while (Guard(reader.NextResult));
        }

        Lists = [.. sheets.Where(sheet => sheet.Filled).Select(sheet => new SourceList(sheet.Name, sheet.Name, sheet.Rows))];
        if (Lists.Count == 0)
        {
            throw new ReadException(ReadProblem.Empty);
        }

        _sheet = options.List is null
            ? sheets.FindIndex(sheet => sheet is { Filled: true, Hidden: false })
            : sheets.FindIndex(sheet => string.Equals(sheet.Name, options.List, StringComparison.OrdinalIgnoreCase));
        if (_sheet < 0 && options.List is null)
        {
            _sheet = sheets.FindIndex(sheet => sheet.Filled);
        }

        if (_sheet < 0)
        {
            throw new ReadException(ReadProblem.ListMissing, options.List) { Lists = Lists };
        }

        (List, _widths) = (sheets[_sheet].Name, sheets[_sheet].Widths);
        _misread = CellScan.Find(stream, List);
    }

    public override IEnumerable<RawRow> Rows()
    {
        using var reader = Open();
        for (var i = 0; i < _sheet; i++)
        {
            Guard(reader.NextResult);
        }

        var merged = (reader.MergeCells ?? []).GroupBy(range => range.FromRow).ToDictionary(group => group.Key, group => group.ToList());
        var open = new List<(CellRange Range, Value Value)>();
        while (Guard(reader.Read))
        {
            var (row, cells) = (reader.Depth, Cells(reader, _widths, _misread));
            open.RemoveAll(cell => cell.Range.ToRow < row);
            foreach (var range in merged.GetValueOrDefault(row, []))
            {
                if (range.FromColumn < cells.Length && !cells[range.FromColumn].IsBlank)
                {
                    open.Add((range, cells[range.FromColumn]));
                }
            }

            // a row with nothing of its own is the second half of the one above, or an empty one
            yield return open.Count == 0 || Array.TrueForAll(cells, cell => cell.IsBlank) ? new RawRow(row + 1, cells) : Fill(row, cells, open);
        }
    }

    /// <summary>A cell that reaches over several rows has its value only in the first of them. The columns it covers are only named, because a year above the whole table is no price.</summary>
    private static RawRow Fill(int row, Value[] cells, List<(CellRange Range, Value Value)> open)
    {
        var from = new Dictionary<int, int>();
        foreach (var (range, value) in open)
        {
            if (range.FromColumn >= cells.Length)
            {
                Array.Resize(ref cells, range.FromColumn + 1);
            }

            if (cells[range.FromColumn].IsBlank)
            {
                cells[range.FromColumn] = value;
                from[range.FromColumn] = range.FromRow + 1;
            }
        }

        var first = Array.FindIndex(cells, cell => !cell.IsBlank);
        var across = open.Where(cell => cell.Range.FromColumn > first && (CellTypes.IsNumber(CellTypes.Of(cell.Value)) || CellTypes.IsInsteadOfPrice(cell.Value.AsText())))
            .SelectMany(cell => Enumerable.Range(cell.Range.FromColumn + 1, cell.Range.ToColumn - cell.Range.FromColumn));
        return new RawRow(row + 1, cells) { FromAbove = from, CoveredByNumber = [.. across] };
    }

    private IExcelDataReader Open()
    {
        _stream.Position = 0;
        return Guard(() => ExcelReaderFactory.CreateReader(_stream, new ExcelReaderConfiguration { FallbackEncoding = TextDecoding.Get(TextEncoding.Windows1252), LeaveOpen = true }));
    }

    private static Value[] Cells(IExcelDataReader reader, IReadOnlyList<int>? widths, IReadOnlyDictionary<(int Row, int Column), string> misread)
    {
        // a sheet with a coloured column can be 16,384 cells wide and still have only five of them filled
        var width = widths is null ? reader.FieldCount : reader.Depth < widths.Count ? Math.Min(widths[reader.Depth], reader.FieldCount) : 0;
        while (width > 0 && Cell(reader, width - 1, misread).Kind == ValueKind.Empty)
        {
            width--;
        }

        var cells = new Value[width];
        for (var i = 0; i < width; i++)
        {
            cells[i] = Cell(reader, i, misread);
        }

        return cells;
    }

    private static Value Cell(IExcelDataReader reader, int index, IReadOnlyDictionary<(int Row, int Column), string> misread) => reader.GetValue(index) switch
    {
        _ when misread.Count > 0 && misread.TryGetValue((reader.Depth, index), out var instead) => Value.OfError(instead),
        null when reader.GetCellError(index) is { } error => Value.OfError(Name(error)),
        null => Value.Empty,
        string text => Value.Of(text),
        bool yes => Value.Of(yes),
        DateTime date => Date(date),

        // the strict format writes dates as text; a time without a day comes with the day of today
        DateTimeOffset date when date.Date == DateTime.Today && IsTime(reader.GetNumberFormatString(index)) => Time(date.TimeOfDay),
        DateTimeOffset date => Date(date.DateTime),
        TimeSpan time => Time(time),
        double number => NumberFormat.Read(number, reader.GetNumberFormatString(index)),
        int number => NumberFormat.Read(number, reader.GetNumberFormatString(index)),
        var other => Value.Of(Convert.ToString(other, CultureInfo.InvariantCulture)),
    };

    /// <summary>Excel knows no day before 1900. A time without a day is a time, and a nothing with the format of a date is shown as the day zero, which is none.</summary>
    private static Value Date(DateTime date) => date.Year >= 1900 ? Value.Of(date) : date.TimeOfDay == TimeSpan.Zero ? Value.Of("00.01.1900") : Time(date.TimeOfDay);

    private static Value Time(TimeSpan time) => Value.Of(time.ToString(time.Days == 0 ? @"hh\:mm\:ss" : @"d\.hh\:mm\:ss", CultureInfo.InvariantCulture));

    private static bool IsTime(string? format) => format is not null && format.Contains('h', StringComparison.OrdinalIgnoreCase) && !format.AsSpan().ContainsAny("dDyY");

    private static string Name(CellError error) => error switch
    {
        CellError.NULL => "#NULL!",
        CellError.DIV0 => "#DIV/0!",
        CellError.VALUE => "#VALUE!",
        CellError.REF => "#REF!",
        CellError.NAME => "#NAME?",
        CellError.NUM => "#NUM!",
        CellError.NA => "#N/A",
        _ => "#" + error,
    };

    private static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is InvalidPasswordException or CryptographicException || (e is InvalidOperationException or NotSupportedException && e.Message.Contains("ncrypt", StringComparison.Ordinal))) // also kinds of encryption the reader does not know
        {
            throw new ReadException(ReadProblem.PasswordProtected, inner: e);
        }
        catch (Exception e) when (e is ExcelReaderException or InvalidDataException or ArithmeticException or System.Xml.XmlException or FormatException or IndexOutOfRangeException or ArgumentException or NullReferenceException or EndOfStreamException or KeyNotFoundException or InvalidOperationException or NotSupportedException)
        {
            throw new ReadException(ReadProblem.Damaged, e.Message, e);
        }
    }
}
