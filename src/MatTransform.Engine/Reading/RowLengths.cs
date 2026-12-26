using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the lines of a CSV with more or fewer cells than they should have. Behind a delimiter too many every value stands in the wrong column, and a line that ends too early
/// was cut in two. It counts all rows first and answers afterwards.
/// </summary>
/// <param name="names">How many cells the header has, 0 when there is none.</param>
/// <param name="prices">Only when the comma divides the cells and nobody has confirmed it.</param>
internal sealed class RowLengths(int names, CutPrices? prices)
{
    private const int RowsToLookAt = 50;

    private static readonly CellType[] Texts = [CellType.Word, CellType.Code];

    private readonly Dictionary<int, int> _counts = [];
    private readonly List<RawRow> _first = [];

    private bool _hasCutPrices;

    /// <summary>Longer lines have too many cells.</summary>
    private int _most = int.MaxValue;

    /// <summary>What the cells of every column look like. Empty cells and an "auf Anfrage" say nothing about it.</summary>
    private HashSet<CellType>[] _seen = [];

    /// <summary>The last column in which most rows have a number, -1 when there is none behind the first one.</summary>
    private int _lastNumber = -1;

    /// <summary>What stands in the last column. DIN 933 and DIN 931 are the same there.</summary>
    private HashSet<string> _atEnd = [];

    /// <summary>What most lines have, and what a line needs to reach the last price.</summary>
    private int _usual;
    private int _least;

    /// <summary>Few lines are shorter than that. When many are, the file leaves out empty cells at the end.</summary>
    private bool _usualIsRule;
    private bool _leastIsRule;

    /// <summary>How well a value fits into a column, by what stands there in the other lines.</summary>
    private enum Fit
    {
        /// <summary>A text among numbers, or a price among words.</summary>
        Strange,

        /// <summary>13,50 among whole numbers or empty cells.</summary>
        Unsure,

        /// <summary>177 among 160,07 or C3 among 01 and 02.</summary>
        Ordinary,

        /// <summary>The others look the same, or the cell is empty.</summary>
        Same,
    }

    public void Count(RawRow row)
    {
        _counts[row.Cells.Length] = _counts.GetValueOrDefault(row.Cells.Length) + 1;
        if (_first.Count < RowsToLookAt)
        {
            _first.Add(row);
        }

        if (row.Cells.Length > names)
        {
            prices?.Count(row.Cells);
        }
    }

    /// <summary>To be called once all rows were counted.</summary>
    public void Decide()
    {
        // a line with a single cell is a group or a text and says nothing about the others
        var rows = RowsWith(length => length > 1);
        var usual = _counts.Where(length => length.Key > 1).OrderByDescending(length => length.Value).ThenByDescending(length => length.Key).FirstOrDefault();

        // when most lines are longer than the header, it lacks a name, or every price was cut at its comma
        var headerLacksName = RowsWith(length => length > Math.Max(names, 1)) * 2 > rows;
        _hasCutPrices = headerLacksName && prices?.AreInMost == true;
        _most = !headerLacksName || _hasCutPrices ? names : usual.Value * 10 >= rows * 6 ? usual.Key : int.MaxValue;

        // the name of a group, or what stands below the list, looks like no article
        var normal = _first.Where(row => row.Cells.Length <= _most && row.Cells.Count(cell => !cell.IsBlank) > 1).ToList();
        var columns = Enumerable.Range(0, normal.Select(row => row.Cells.Length).DefaultIfEmpty().Max())
            .Select(i => normal.Where(row => i < row.Cells.Length && !row.Cells[i].IsBlank && !CellTypes.IsInsteadOfPrice(row.Cells[i].AsText())).Select(row => CellTypes.Of(row.Cells[i])).ToList()).ToList();
        _seen = [.. columns.Select(column => column.ToHashSet())];
        _lastNumber = columns.FindLastIndex(column => column.Count > 0 && column.Count(CellTypes.IsNumber) * 10 >= column.Count * 6) is > 0 and var last ? last : -1;
        _atEnd = [.. normal.Where(row => row.Cells.Length == _most).Select(row => Looks(row.Cells[^1]))];

        // a line with all cells the header has names for is long enough
        _usual = Math.Min(usual.Key, names == 0 ? int.MaxValue : names);
        _least = _lastNumber < 0 ? _usual : Math.Min(_lastNumber + 1, _usual);
        _usualIsRule = IsRule(_usual);
        _leastIsRule = IsRule(_least);

        int RowsWith(Func<int, bool> of) => _counts.Where(length => of(length.Key)).Sum(length => length.Value);

        bool IsRule(int least) => RowsWith(length => length < least) is var shorter && (shorter * 10 <= _counts.Values.Sum() || (shorter == 1 && rows > 1));
    }

    public bool IsTooLong(RawRow row) => row.Cells.Length > _most && ((_hasCutPrices && prices!.AreIn(row.Cells) == true) || HasMoved(row.Cells));

    /// <summary>The line ends before the last price, or it lacks a cell and something else stands where the price should be.</summary>
    public bool IsTooShort(RawRow row)
    {
        var cells = row.Cells;
        if (row.IsJoined || cells.Length < _least)
        {
            return row.IsJoined || _leastIsRule || (cells.Length == 1 && _least > 2);
        }

        return cells.Length < _usual && _usualIsRule && _lastNumber >= 0 && !CellTypes.IsNumber(CellTypes.Of(cells[_lastNumber])) && !CellTypes.IsInsteadOfPrice(cells[_lastNumber].AsText());
    }

    /// <summary>
    /// A delimiter too many inside of a text moves everything behind it to the right. So the rest of the line, from some column on, fits better when all of it goes back to the left:
    /// Bogen 1 | 2 | 13,50 | Stk below Text | Preis | Einheit. A note behind the last column does not fit into that one better than what stands there.
    /// When a number stands behind the last column, or no column holds numbers, nobody can tell.
    /// </summary>
    private bool HasMoved(Value[] cells)
    {
        if (cells.Skip(_most).Any(cell => _lastNumber < 0 ? !cell.IsBlank : CellTypes.IsNumber(CellTypes.Of(cell))))
        {
            return true;
        }

        for (var by = 1; by <= cells.Length - _most; by++)
        {
            var gain = 0;
            for (var i = _most - 1; i > 0; i--)
            {
                // an empty cell may stand anywhere, but it takes no place from a price without cents
                gain += (cells[i + by].IsBlank ? Fit.Ordinary : FitOf(cells[i + by], i)) - FitOf(cells[i], i);
                if (gain > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private Fit FitOf(Value cell, int column)
    {
        // no other line is that long, or there is none
        if (column >= _seen.Length)
        {
            return Fit.Ordinary;
        }

        var (type, seen) = (CellTypes.Of(cell), _seen[column]);
        var hasNumbers = seen.Contains(CellType.Whole) || seen.Contains(CellType.Amount);
        if (type == CellType.Blank || (hasNumbers && CellTypes.IsInsteadOfPrice(cell.AsText())))
        {
            return Fit.Same;
        }

        // Stk behind "lang" belongs into the last column, but "neu" behind Stk is a note
        if (column == _most - 1 && type is CellType.Word or CellType.Code && seen.Overlaps(Texts))
        {
            return _atEnd.Contains(Looks(cell)) ? Fit.Same : Fit.Ordinary;
        }

        return type switch
        {
            _ when seen.Count == 0 => Fit.Unsure,
            _ when seen.Contains(type) => Fit.Same,
            CellType.Word => seen.Contains(CellType.Code) ? Fit.Same : Fit.Strange,
            CellType.Code or CellType.Measure when seen.Overlaps(Texts) => Fit.Same,
            CellType.Code => hasNumbers && !seen.Contains(CellType.Amount) ? Fit.Ordinary : Fit.Strange,
            CellType.Whole => seen.Contains(CellType.Code) ? Fit.Same : seen.SetEquals([CellType.Word]) ? Fit.Strange : Fit.Ordinary,
            CellType.Amount => seen.Contains(CellType.Measure) ? Fit.Ordinary : seen.Contains(CellType.Whole) ? Fit.Unsure : Fit.Strange,
            _ => hasNumbers || seen.Contains(CellType.Code) ? Fit.Unsure : Fit.Strange,
        };
    }

    private static string Looks(Value cell) => CellTypes.Of(cell) == CellType.Code ? CellTypes.Shape(cell.AsText()) : cell.AsText();
}
