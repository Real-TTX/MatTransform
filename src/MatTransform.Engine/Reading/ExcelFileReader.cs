using System.Globalization;
using ExcelDataReader;
using ExcelDataReader.Exceptions;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

internal sealed class ExcelFileReader : RawReader
{
    private readonly Stream _stream;
    private readonly int _sheet;
    private readonly IReadOnlyDictionary<(int Row, int Column), string> _notCalculated;

    public ExcelFileReader(Stream stream, ReadOptions options)
    {
        _stream = stream;
        TextDecoding.Prepare();
        var sheets = new List<(string Name, bool Hidden, int Rows, bool Filled)>();
        using (var reader = Open())
        {
            do
            {
                var filled = false;
                while (!filled && Guard(reader.Read))
                {
                    filled = !new RawRow(0, Cells(reader, null)).IsBlank;
                }

                sheets.Add((reader.Name, !string.Equals(reader.VisibleState, "visible", StringComparison.OrdinalIgnoreCase), reader.RowCount, filled));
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
            throw new ReadException(ReadProblem.ListMissing, options.List);
        }

        List = sheets[_sheet].Name;
        _notCalculated = FormulaScan.Find(stream, List);
    }

    public override IEnumerable<RawRow> Rows()
    {
        using var reader = Open();
        for (var i = 0; i < _sheet; i++)
        {
            Guard(reader.NextResult);
        }

        // a cell that reaches over several rows has its value only in the first of them
        var merged = (reader.MergeCells ?? []).Where(range => range.ToRow > range.FromRow).GroupBy(range => range.FromRow).ToDictionary(group => group.Key, group => group.ToList());
        var open = new List<(int LastRow, int Column, Value Value)>();
        while (Guard(reader.Read))
        {
            var (row, cells) = (reader.Depth, Cells(reader, _notCalculated));
            open.RemoveAll(cell => cell.LastRow < row);
            foreach (var (_, column, value) in open)
            {
                if (column >= cells.Length)
                {
                    Array.Resize(ref cells, column + 1);
                }

                cells[column] = cells[column].IsBlank ? value : cells[column];
            }

            foreach (var range in merged.GetValueOrDefault(row, []))
            {
                if (range.FromColumn < cells.Length && !cells[range.FromColumn].IsBlank)
                {
                    open.Add((range.ToRow, range.FromColumn, cells[range.FromColumn]));
                }
            }

            yield return new RawRow(row + 1, cells);
        }
    }

    private IExcelDataReader Open()
    {
        _stream.Position = 0;
        return Guard(() => ExcelReaderFactory.CreateReader(_stream, new ExcelReaderConfiguration { FallbackEncoding = TextDecoding.Get(TextEncoding.Windows1252), LeaveOpen = true }));
    }

    private static Value[] Cells(IExcelDataReader reader, IReadOnlyDictionary<(int Row, int Column), string>? notCalculated)
    {
        // a sheet with a coloured column can be 16,384 cells wide and still have only five of them filled
        var width = reader.FieldCount;
        while (width > 0 && Cell(reader, width - 1, notCalculated).Kind == ValueKind.Empty)
        {
            width--;
        }

        var cells = new Value[width];
        for (var i = 0; i < width; i++)
        {
            cells[i] = Cell(reader, i, notCalculated);
        }

        return cells;
    }

    private static Value Cell(IExcelDataReader reader, int index, IReadOnlyDictionary<(int Row, int Column), string>? notCalculated) => reader.GetValue(index) switch
    {
        null when reader.GetCellError(index) is { } error => Value.OfError(Name(error)),
        null when notCalculated is { Count: > 0 } && notCalculated.TryGetValue((reader.Depth, index), out var formula) => Value.OfError(formula),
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
        catch (InvalidPasswordException e)
        {
            throw new ReadException(ReadProblem.PasswordProtected, inner: e);
        }
        catch (Exception e) when (e is ExcelReaderException or InvalidDataException or System.Xml.XmlException or FormatException or IndexOutOfRangeException or ArgumentException or NullReferenceException or EndOfStreamException or KeyNotFoundException)
        {
            throw new ReadException(ReadProblem.Damaged, e.Message, e);
        }
    }
}
