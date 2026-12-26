using System.Text.RegularExpressions;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the lines of a CSV with more or fewer cells than they should have. Behind a delimiter too many every value stands in the wrong column, and a line that ends too early
/// was cut in two. It counts all rows first and answers afterwards.
/// </summary>
/// <param name="names">How many cells the header has, 0 when there is none.</param>
/// <param name="mayCutPrices">The comma divides the cells and nobody has confirmed it.</param>
internal sealed partial class RowLengths(int names, bool mayCutPrices)
{
    private const int RowsToLookAt = 50;

    private readonly Dictionary<int, int> _counts = [];
    private readonly List<RawRow> _first = [];

    /// <summary>Where all longer lines have 12 and 50 side by side, null before the first one.</summary>
    private HashSet<int>? _cuts;

    /// <summary>Where a line has 12 and 05. Nothing but a price looks like that.</summary>
    private readonly HashSet<int> _cents = [];

    private bool _hasCutPrices;

    /// <summary>Longer lines have too many cells.</summary>
    private int _most = int.MaxValue;

    /// <summary>The columns in which most rows have a number, and what all their cells look like. The first one is left out: nothing can move it.</summary>
    private Dictionary<int, HashSet<CellType>> _numbers = [];
    private int _lastNumber = -1;

    /// <summary>What most lines have, and what a line needs to reach the last price.</summary>
    private int _usual;
    private int _least;

    /// <summary>Few lines are shorter than that. When many are, the file leaves out empty cells at the end.</summary>
    private bool _usualIsRule;
    private bool _leastIsRule;

    public void Count(RawRow row)
    {
        var cells = row.Cells;
        _counts[cells.Length] = _counts.GetValueOrDefault(cells.Length) + 1;
        if (_first.Count < RowsToLookAt)
        {
            _first.Add(row);
        }

        if (mayCutPrices && cells.Length > Math.Max(names, 2) && _cuts is not { Count: 0 })
        {
            var cuts = Enumerable.Range(1, cells.Length - 2).Where(i => CellTypes.Of(cells[i]) == CellType.Whole && Cents().IsMatch(cells[i + 1].AsText().Trim())).ToList();
            _cuts = _cuts is null ? [.. cuts] : [.. _cuts.Intersect(cuts)];
            _cents.UnionWith(cuts.Where(i => cells[i + 1].AsText().Trim() is ['0', _, ..]));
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
        _hasCutPrices = headerLacksName && _cuts is { Count: > 0 } && (names > 0 || _cuts.Overlaps(_cents));
        _most = !headerLacksName || _hasCutPrices ? names : usual.Value * 10 >= rows * 6 ? usual.Key : int.MaxValue;

        var normal = _first.Where(row => row.Cells.Length > 1 && row.Cells.Length <= _most).ToList();
        _numbers = normal.SelectMany(row => row.Cells.Select((cell, i) => (Place: i, Type: CellTypes.Of(cell))).Skip(1)).GroupBy(cell => cell.Place, cell => cell.Type)
            .Where(column => column.Count(CellTypes.IsNumber) * 10 >= normal.Count * 6).ToDictionary(column => column.Key, column => column.ToHashSet());
        _lastNumber = _numbers.Keys.DefaultIfEmpty(-1).Max();

        // a line with all cells the header has names for is long enough
        _usual = Math.Min(usual.Key, names == 0 ? int.MaxValue : names);
        _least = _lastNumber < 0 ? _usual : Math.Min(_lastNumber + 1, _usual);
        _usualIsRule = IsRule(_usual);
        _leastIsRule = IsRule(_least);

        int RowsWith(Func<int, bool> of) => _counts.Where(length => of(length.Key)).Sum(length => length.Value);

        bool IsRule(int least) => RowsWith(length => length < least) is var shorter && (shorter * 10 <= _counts.Values.Sum() || (shorter == 1 && rows > 1));
    }

    public bool IsTooLong(RawRow row) => row.Cells.Length > _most && (_hasCutPrices || HasMoved(row.Cells));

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
    /// A note behind the last price and empty cells at the end do no harm. In all other lines the values have moved: a number stands where the others have none, a text stands
    /// where they have one, or a note follows a number that is missing or looks different from theirs, as in Rohr 1 | 2 | auf Anfrage.
    /// </summary>
    private bool HasMoved(Value[] cells)
    {
        var types = Array.ConvertAll(cells, CellTypes.Of);
        var hasNote = types.Skip(_most).Any(type => type != CellType.Blank);
        return (_lastNumber >= 0 && HasNumber(_lastNumber + 1)) || (hasNote && _lastNumber != _most - 1) || _numbers.Any(column => types[column.Key] switch
        {
            CellType.Word => !CellTypes.IsInsteadOfPrice(cells[column.Key].AsText()) && HasNumber(column.Key),
            CellType.Code => !column.Value.Contains(CellType.Code) && HasNumber(column.Key),
            var type => hasNote && (type == CellType.Blank || !column.Value.Contains(type)),
        });

        bool HasNumber(int from) => types.Skip(from).Any(CellTypes.IsNumber);
    }

    /// <summary>What a comma cuts off from a price: 50 or 5 behind 12, 249.50 behind 1.</summary>
    [GeneratedRegex(@"^(?:[0-9]{1,2}|[0-9]{3}\.[0-9]+)(?:\s*(?:€|EUR))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Cents();
}
