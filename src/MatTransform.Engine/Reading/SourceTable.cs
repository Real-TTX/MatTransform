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

    /// <summary>The number of the article came down from a merged cell of Excel, so the row above has the same one.</summary>
    public bool RepeatedNumber { get; init; }

    /// <summary>A price that is merged across several columns stands only in the first of them.</summary>
    public bool MergedAcross { get; init; }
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
    private const int RowsBetweenCounts = 1000;

    private readonly RawReader _reader;
    private readonly int[] _places;

    /// <summary>The places of the columns with a name, of those that say which article it is, and of those among them that say it with a number.</summary>
    private readonly HashSet<int> _named;
    private readonly HashSet<int> _articles;
    private readonly HashSet<int> _numbers;

    /// <summary>Only for CSV, null for all others.</summary>
    private readonly RowLengths? _lengths;

    private SourceTable(FileKind kind, RawReader reader, ReadOptions options, long mostCells, CancellationToken stop)
    {
        Kind = kind;
        _reader = reader;
        Stop = stop;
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
        using (var rows = RawRows().GetEnumerator())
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
            var lengths = HeaderRow == 0 ? LengthsBelow([]) : null;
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

            RowLengths? LengthsBelow(Value[] header) =>
                kind == FileKind.Delimited ? new RowLengths(header.Length, Delimiter == ',' && options.Delimiter is null ? new CutPrices(header) : null) : null;

            void Take(RawRow raw)
            {
                if (raw.Cells.Length > MostColumns)
                {
                    throw new ReadException(ReadProblem.TooWide, reader.List) { Lists = reader.Lists };
                }

                while (scouts.Count < raw.Cells.Length)
                {
                    scouts.Add(new ColumnScout());
                }

                var row = WithoutHeader(raw);
                foreach (var (i, word) in WordsForHeader(raw, row))
                {
                    scouts[i].Header = $"{scouts[i].Header} {word}".Trim();
                }

                if (row.Number == HeaderRow)
                {
                    headerSeen = true;
                    lengths = LengthsBelow(row.Cells);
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

                    if (RowCount % RowsBetweenCounts == 0)
                    {
                        CountCells();
                    }
                }
            }
        }

        for (var i = 0; i < reader.Names?.Count; i++)
        {
            // a name that only stands in an empty row
            if (i == scouts.Count)
            {
                scouts.Add(new ColumnScout());
            }

            scouts[i].Header = OneLine(reader.Names[i]);
        }

        CountCells();

        Start = show;
        UsualNumbers = kind is FileKind.Json or FileKind.Xml ? NumberStyle.English : NumberStyle.German;
        _named = [.. Enumerable.Range(0, scouts.Count).Where(i => scouts[i].Header.Length > 0)];
        _numbers = [.. _named.Where(i => ValueName.Of(scouts[i].Header).IsNumber)];
        _articles = [.. _numbers, .. _named.Where(i => ValueName.Of(scouts[i].Header).IsArticles)];
        (Columns, _places) = Name(scouts, noHeader: HeaderRow == 0 && reader.Names is null, UsualNumbers);

        void CountCells()
        {
            if ((long)RowCount * scouts.Count(scout => scout.IsColumn) > mostCells)
            {
                throw new ReadException(ReadProblem.TooManyCells, reader.List) { Lists = reader.Lists };
            }
        }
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

    /// <summary>Whoever reads rows after this was cancelled gets an <see cref="OperationCanceledException"/>.</summary>
    public CancellationToken Stop { get; set; }

    /// <summary>JSON and XML come from programs, and those write 1.5.</summary>
    internal NumberStyle UsualNumbers { get; }

    /// <param name="stream">Has to be seekable: the file is read more than once.</param>
    /// <param name="fileName">Only the ending counts, and only when the content does not say what the file is.</param>
    /// <param name="mostCells">Rows times columns. A list with more is refused as soon as it is known.</param>
    /// <param name="stop">Breaks the opening off. It also becomes <see cref="Stop"/>.</param>
    /// <exception cref="ReadException">The file as a whole cannot be read.</exception>
    public static SourceTable Open(Stream stream, string fileName, ReadOptions? options = null, long mostCells = long.MaxValue, CancellationToken stop = default)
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
            FileKind.Excel => new ExcelFileReader(stream, options, stop),
            FileKind.Json => new JsonFileReader(stream, options, stop),
            FileKind.Xml => new XmlFileReader(stream, options),
            _ => new DelimitedReader(stream, options),
        };
        try
        {
            return new SourceTable(kind, reader, options, mostCells, stop);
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
        foreach (var raw in RawRows())
        {
            var row = WithoutHeader(raw);
            if (row.Number <= HeaderRow || row.IsBlank)
            {
                continue;
            }

            var cells = new Value[Columns.Count];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = _places[i] < row.Cells.Length ? row.Cells[_places[i]] : Value.Empty;
            }

            yield return new SourceRow(row.Number, cells)
            {
                TooManyCells = _lengths?.IsTooLong(row) == true,
                TooFewCells = _lengths?.IsTooShort(row) == true,
                RepeatedNumber = HasRepeatedNumber(row),
                MergedAcross = row.CoveredByNumber?.Any(i => _named.Contains(i) && !IsFilled(row, i)) == true,
            };
        }
    }

    /// <summary>All rows as they stand in the file, also the empty ones: a sheet may have a million of them, and nothing is read from the stream meanwhile.</summary>
    private IEnumerable<RawRow> RawRows()
    {
        foreach (var row in _reader.Rows())
        {
            Stop.ThrowIfCancellationRequested();
            yield return row;
        }
    }

    /// <summary>
    /// The number of a group or of a supplier is no reason, because it stands for many articles, and neither is a name: "Shirt" stands above its sizes. When no name says where the
    /// number of the article is, a code in the first column is one.
    /// </summary>
    private bool HasRepeatedNumber(RawRow row)
    {
        if (row.FromAbove is null)
        {
            return false;
        }

        var articles = _articles.Where(i => IsFilled(row, i)).ToList();
        return articles.Count > 0 ? articles.TrueForAll(row.FromAbove.ContainsKey) && articles.Exists(i => _numbers.Contains(i) || CellTypes.CouldBeArticle(row.Cells[i].AsText()))
            : _articles.Count == 0 && row.FromAbove.ContainsKey(0) && IsFilled(row, 0) && !Columns[0].Scout.HoldsCodes && CellTypes.Of(row.Cells[0]) == CellType.Code;
    }

    private static bool IsFilled(RawRow row, int i) => i < row.Cells.Length && !row.Cells[i].IsBlank;

    /// <summary>
    /// Names merged over two rows come down into the lower one, "Nr | netto | kg". They are no values there, and with nothing but units or known names beside them the row belongs to
    /// the header.
    /// </summary>
    private RawRow WithoutHeader(RawRow row)
    {
        if (row.FromAbove?.Values.Any(from => from <= HeaderRow) != true || row.Number <= HeaderRow)
        {
            return row;
        }

        Value[] cells = [.. row.Cells.Select((cell, i) => row.FromAbove.GetValueOrDefault(i, int.MaxValue) <= HeaderRow ? Value.Empty : cell)];
        return row with { Cells = Array.TrueForAll(cells, cell => cell.IsBlank || KnownNames.IsUnit(cell.AsText()) || KnownNames.Contains(cell.AsText())) ? [] : cells };
    }

    /// <summary>The words of a row that belongs to the header make the names complete: "Preis" above "netto". A unit is no part of a name.</summary>
    private static IEnumerable<(int Place, string Word)> WordsForHeader(RawRow raw, RawRow row) => row.Cells.Length > 0 ? []
        : raw.Cells.Select((cell, i) => (Place: i, Word: OneLine(cell.AsText()))).Where(cell => cell.Word.Length > 0 && raw.FromAbove?.ContainsKey(cell.Place) == false && !KnownNames.IsUnit(cell.Word));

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
        var file = FileStyle.Vote([.. scouts.Select(scout => (scout.Style, scout.VoiceFor(Voice.Unused)))], usual);
        var columns = new List<SourceColumn>();
        var places = new List<int>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unnamed = 0;
        for (var i = 0; i < scouts.Count; i++)
        {
            var scout = scouts[i];
            var name = noHeader ? new MadeUpName(i + 1, InHeadings: false).ToString() : scout.Header;
            if (name.Length == 0)
            {
                name = new MadeUpName(++unnamed, InHeadings: true).ToString();
            }

            if (!scout.IsColumn)
            {
                continue;
            }

            var free = name;
            for (var suffix = 2; !used.Add(free); suffix++)
            {
                free = $"{name}_{suffix}";
            }

            columns.Add(new SourceColumn(free, i, scout, file));
            places.Add(i);
        }

        return (columns, [.. places]);
    }

    private static string OneLine(string header) => string.Join(' ', header.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
