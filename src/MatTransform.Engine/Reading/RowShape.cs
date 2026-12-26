using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// What the rows of a CSV have in common: how many cells, which of them hold numbers, and what an article number looks like. It tells a line that is a row of its own from a
/// line inside of a text. The best witness is the first cell: A2 is an article next to A1, "ab 10" and "Breite" are not.
/// </summary>
internal sealed class RowShape
{
    private readonly char _delimiter;
    private readonly int[] _numbers;
    private readonly FirstCell? _first;

    private RowShape(char delimiter, int cells, int[] numbers, FirstCell? first)
    {
        _delimiter = delimiter;
        Cells = cells;
        _numbers = numbers;
        _first = first;
    }

    /// <summary>The usual number of cells.</summary>
    public int Cells { get; }

    /// <summary>So many rows in a row inside of one cell are no accident. An article number proves it at once, names and prices need more.</summary>
    public int Enough => _first is not null ? 1 : HasNumbers ? 3 : 20;

    public bool HasNumbers => _numbers.Length > 0;

    /// <summary>The article numbers look alike.</summary>
    public bool KnowsArticles => _first is not null;

    /// <param name="rows">The first rows. A quote without a partner may have swallowed some of them, so rows over several lines do not say how many cells there are.</param>
    /// <returns>Null when no row has two cells.</returns>
    public static RowShape? Of(List<List<string>> rows, char delimiter)
    {
        var usual = rows.Where(row => row.Count > 1 && !row.Exists(IsLong)).GroupBy(row => row.Count).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key).FirstOrDefault()?.Key;
        if (usual is not { } cells)
        {
            return null;
        }

        // the first one is most likely the header
        var below = rows.Skip(1).Where(row => row.Count > 1).ToList();
        var first = FirstCell.Of([.. below.Select(row => row[0].Trim()).Where(cell => !IsLong(cell))]);
        var whole = below.FindAll(row => row.Count == cells);
        var numbers = Enumerable.Range(0, cells).Where(i => (i > 0 || first is null) && whole.Count > 0 && whole.Count(row => CellTypes.IsNumber(row[i])) * 10 >= whole.Count * 6).ToArray();
        return new RowShape(delimiter, cells, numbers, first);

        static bool IsLong(string cell) => cell.Contains('\n', StringComparison.Ordinal);
    }

    /// <summary>The line has all cells of a row, or at least a number where the others have one.</summary>
    public bool IsComplete(string line) => line.Split(_delimiter) is var cells && (cells.Length == Cells || (cells.Length <= Cells && HoldsNumbers(cells) > 0));

    /// <summary>The line is a row of its own: it begins with an article number, or it has all cells and no text where the others have a number.</summary>
    public bool IsRow(string line)
    {
        var cells = line.Split(_delimiter);
        return _first is { } first
            ? IsComplete(line) && first.Fits(Bare(cells[0]))
            : cells.Length == Cells && Array.TrueForAll(_numbers, i => IsNumberOrNone(Bare(cells[i])));
    }

    /// <summary>The cell is an article number like the others.</summary>
    public bool IsArticle(string cell) => _first is { } first && first.Fits(cell.Trim());

    /// <summary>A row that was put together from pieces is one when the numbers behind its first piece stand where the others have them, and no text does.</summary>
    /// <param name="first">The number of cells in the first piece.</param>
    public bool IsWhole(List<string> cells, int first) =>
        cells.Count == Cells && _numbers.Any(i => i >= first && CellTypes.IsNumber(cells[i])) && Array.TrueForAll(_numbers, i => IsNumberOrNone(cells[i].Trim()));

    /// <summary>The better of two ways to cut a line has numbers where the others have them, then the usual number of cells.</summary>
    public bool FitsBetter(string[] cells, string[] than) => (HoldsNumbers(cells), cells.Length == Cells).CompareTo((HoldsNumbers(than), than.Length == Cells)) > 0;

    private int HoldsNumbers(string[] cells) => _numbers.Count(i => i < cells.Length && CellTypes.IsNumber(Bare(cells[i])));

    private static bool IsNumberOrNone(string cell) => cell.Length == 0 || CellTypes.IsNumber(cell) || CellTypes.IsInsteadOfPrice(cell);

    private static string Bare(string cell) => cell.Trim(' ', '"', '=');

    /// <summary>What nearly all article numbers look like. The length counts for plain numbers only: 10 is no article next to 4711, but A10 is one next to A1.</summary>
    /// <param name="Shape">Null when they are mixed, as 4711 | BX9 | KH-12. Then everything with digits and without a blank may be one.</param>
    private sealed record FirstCell(string? Shape, int Shortest, int Longest)
    {
        private const string Digits = "0";

        /// <returns>Null when the first cells are words or names like Rohr 15.</returns>
        public static FirstCell? Of(List<string> cells)
        {
            var articles = cells.Where(CellTypes.CouldBeArticle).ToList();
            if (articles.Count == 0 || articles.Count * 2 < cells.Count)
            {
                return null;
            }

            var most = articles.GroupBy(CellTypes.Shape).MaxBy(group => group.Count())!;
            return most.Count() * 10 < articles.Count * 9 ? new FirstCell(null, 0, 0) : new FirstCell(most.Key, most.Min(cell => cell.Length), most.Max(cell => cell.Length));
        }

        public bool Fits(string cell) => Shape is null
            ? CellTypes.CouldBeArticle(cell)
            : CellTypes.Shape(cell) == Shape && (Shape != Digits || (cell.Length >= Shortest && cell.Length <= Longest + 1));
    }
}
