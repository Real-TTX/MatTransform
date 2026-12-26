using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>A row with its values in the order of the columns.</summary>
/// <param name="Number">The number of the row in the file, counted from one.</param>
public sealed record SourceRow(int Number, IReadOnlyList<Value> Cells)
{
    /// <summary>
    /// The line has more cells than the header and most other lines have not. There is a delimiter too many in it, so every value behind that one stands in the wrong column.
    /// </summary>
    public bool TooManyCells { get; init; }

    /// <summary>
    /// The line ends before the last number the others have: a delimiter is missing, or a line break has cut a text in two. When the lines below held the rest of the row, they
    /// are part of it now.
    /// </summary>
    public bool TooFewCells { get; init; }
}

/// <summary>
/// A list from a file: what was recognised, the columns, and the rows as often as they are needed. Opening reads the file once from start to end;
/// the rows are never all in memory at the same time. The stream has to stay open for as long as rows are read.
/// </summary>
public sealed class SourceTable : IDisposable
{
    private const int RowsToFindHeader = 50;
    private const int RowsToShow = 20;
    private const int MostColumns = 16_384;

    private readonly RawReader _reader;
    private readonly int[] _places;

    /// <summary>Only for CSV, null for all others.</summary>
    private readonly RowLengths? _lengths;

    private SourceTable(FileKind kind, RawReader reader, ReadOptions options)
    {
        Kind = kind;
        _reader = reader;
        if (reader is DelimitedReader delimited)
        {
            Delimiter = delimited.Delimiter;
            Encoding = delimited.Encoding;
            DamagedCharacters = delimited.DamagedCharacters;
        }

        var scouts = new List<ColumnScout>();
        var start = new List<RawRow>();
        var show = new List<SourceRow>();
        int? header = options.HeaderRow;
        using (var rows = reader.Rows().GetEnumerator())
        {
            // the first rows wait until it is known which of them holds the names
            while (start.Count < RowsToFindHeader && rows.MoveNext())
            {
                if (show.Count < RowsToShow)
                {
                    show.Add(new SourceRow(rows.Current.Number, rows.Current.Cells));
                }

                if (!rows.Current.IsBlank)
                {
                    start.Add(rows.Current);
                }
            }

            if (start.Count == 0)
            {
                throw new ReadException(ReadProblem.Empty);
            }

            HeaderRow = reader.Names is not null ? 0 : header ?? HeaderFinder.Find(start);
            var mayCutPrices = Delimiter == ',' && options.Delimiter is null;
            var lengths = kind == FileKind.Delimited && HeaderRow == 0 ? new RowLengths(0, mayCutPrices) : null;
            var headerSeen = HeaderRow == 0;
            foreach (var row in start)
            {
                Take(row);
            }

            while (rows.MoveNext())
            {
                Take(rows.Current);
            }

            if (!headerSeen)
            {
                throw new ReadException(ReadProblem.HeaderRowMissing, HeaderRow.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            lengths?.Decide();
            _lengths = lengths;

            void Take(RawRow row)
            {
                if (row.Cells.Length > MostColumns)
                {
                    throw new ReadException(ReadProblem.TooWide, reader.List);
                }

                while (scouts.Count < row.Cells.Length)
                {
                    scouts.Add(new ColumnScout());
                }

                if (row.Number == HeaderRow)
                {
                    headerSeen = true;
                    lengths = kind == FileKind.Delimited ? new RowLengths(row.Cells.Length, mayCutPrices) : null;
                    for (var i = 0; i < row.Cells.Length; i++)
                    {
                        scouts[i].Header = OneLine(row.Cells[i].AsText());
                    }
                }
                else if (row.Number > HeaderRow && !row.IsBlank)
                {
                    RowCount++;
                    lengths?.Count(row);
                    for (var i = 0; i < row.Cells.Length; i++)
                    {
                        scouts[i].Look(row.Cells[i]);
                    }
                }
            }
        }

        for (var i = 0; i < reader.Names?.Count; i++)
        {
            scouts[i].Header = OneLine(reader.Names[i]);
        }

        Start = show;
        UsualNumbers = kind is FileKind.Json or FileKind.Xml ? NumberStyle.English : NumberStyle.German;
        (Columns, _places) = Name(scouts, noHeader: HeaderRow == 0 && reader.Names is null, UsualNumbers);
    }

    public FileKind Kind { get; }

    /// <summary>What divides the cells of a CSV file.</summary>
    public char? Delimiter { get; }

    /// <summary>The encoding of a CSV file.</summary>
    public TextEncoding? Encoding { get; }

    /// <summary>
    /// Places in a CSV file that are no characters in its encoding, as when a name was cut off in the middle of an ü. In UTF-8 each of them became a question mark in a diamond;
    /// in Windows-1252 many of them are the umlauts of a DOS program.
    /// </summary>
    public int DamagedCharacters { get; }

    /// <summary>The sheets or lists to choose from.</summary>
    public IReadOnlyList<SourceList> Lists => _reader.Lists;

    /// <summary>The sheet or list that is read.</summary>
    public string? List => _reader.List;

    /// <summary>The number of the row with the names, 0 when there is none.</summary>
    public int HeaderRow { get; }

    public IReadOnlyList<SourceColumn> Columns { get; }

    /// <summary>The number of rows that are not empty, without the header.</summary>
    public int RowCount { get; private set; }

    /// <summary>The first rows as they stand in the file, with title and header.</summary>
    public IReadOnlyList<SourceRow> Start { get; }

    /// <summary>JSON and XML come from programs, and those write 1.5.</summary>
    internal NumberStyle UsualNumbers { get; }

    /// <param name="stream">Has to be seekable: the file is read more than once.</param>
    /// <param name="fileName">Only the ending counts, and only when the content does not say what the file is.</param>
    /// <exception cref="ReadException">The file as a whole cannot be read.</exception>
    public static SourceTable Open(Stream stream, string fileName, ReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(fileName);
        if (!stream.CanSeek)
        {
            throw new ArgumentException("The file is read more than once, so the stream has to be seekable.", nameof(stream));
        }

        options ??= ReadOptions.Automatic;
        if (stream.Length == 0)
        {
            throw new ReadException(ReadProblem.Empty);
        }

        var kind = options.Kind ?? FileKinds.Detect(stream, fileName);
        RawReader reader = kind switch
        {
            FileKind.Excel => new ExcelFileReader(stream, options),
            FileKind.Json => new JsonFileReader(stream, options),
            FileKind.Xml => new XmlFileReader(stream, options),
            _ => new DelimitedReader(stream, options),
        };
        try
        {
            return new SourceTable(kind, reader, options);
        }
        catch
        {
            (reader as IDisposable)?.Dispose();
            throw;
        }
    }

    /// <summary>All rows below the header that are not empty.</summary>
    public IEnumerable<SourceRow> Rows()
    {
        foreach (var row in _reader.Rows())
        {
            if (row.Number <= HeaderRow || row.IsBlank)
            {
                continue;
            }

            var cells = new Value[Columns.Count];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = _places[i] < row.Cells.Length ? row.Cells[_places[i]] : Value.Empty;
            }

            yield return new SourceRow(row.Number, cells) { TooManyCells = _lengths?.IsTooLong(row) == true, TooFewCells = _lengths?.IsTooShort(row) == true };
        }
    }

    /// <summary>The place of a column by its name; capital and small letters are the same. Minus one when there is none.</summary>
    public int IndexOf(string column)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            if (string.Equals(Columns[i].Name, column, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    public void Dispose() => (_reader as IDisposable)?.Dispose();

    private static (IReadOnlyList<SourceColumn> Columns, int[] Places) Name(List<ColumnScout> scouts, bool noHeader, NumberStyle usual)
    {
        var file = FileStyle.Vote([], unused: [.. scouts.Where(scout => !scout.HoldsCodes).Select(scout => scout.Style)], texts: [], usual);
        var columns = new List<SourceColumn>();
        var places = new List<int>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unnamed = 0;
        for (var i = 0; i < scouts.Count; i++)
        {
            var scout = scouts[i];
            var name = noHeader ? $"Column {i + 1}" : scout.Header;
            if (name.Length == 0)
            {
                name = $"Empty{++unnamed}";
            }

            if (scout.Filled == 0 && scout.Header.Length == 0)
            {
                continue;
            }

            var free = name;
            for (var suffix = 2; !used.Add(free); suffix++)
            {
                free = $"{name}_{suffix}";
            }

            columns.Add(new SourceColumn(free, scout, file));
            places.Add(i);
        }

        return (columns, [.. places]);
    }

    private static string OneLine(string header) => string.Join(' ', header.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
