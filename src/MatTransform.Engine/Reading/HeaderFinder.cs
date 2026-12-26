using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the row with the names. Each row is compared with the rows below it: a name is a word above numbers or above article numbers, a value looks like the values below it.
/// </summary>
internal sealed class HeaderFinder
{
    private const int RowsBelow = 20;

    private readonly List<RawRow> _rows;
    private readonly List<CellType[]> _types;
    private readonly int _width;

    private HeaderFinder(List<RawRow> rows)
    {
        _rows = rows;
        _types = rows.ConvertAll(row => Array.ConvertAll(row.Cells, CellTypes.Of));

        // a single row with too many cells is no measure
        var widths = Enumerable.Range(0, rows.Count).GroupBy(Filled).ToDictionary(group => group.Key, group => group.Count());
        _width = widths.Where(entry => entry.Value > 1).Select(entry => entry.Key).DefaultIfEmpty(widths.Keys.Max()).Max();
    }

    private enum Verdict
    {
        /// <summary>A title, or a group in the middle of the list.</summary>
        Narrow,
        Values,

        /// <summary>Words above words: nobody can tell.</summary>
        Unclear,
        Names,
    }

    /// <param name="rows">The first rows of the file that are not empty.</param>
    /// <returns>The number of the row, 0 when the file starts with data.</returns>
    public static int Find(List<RawRow> rows) => new HeaderFinder(rows).Find();

    private int Find()
    {
        var best = -1;
        for (var i = 0; i < _rows.Count; i++)
        {
            var verdict = Judge(i);
            if (verdict == Verdict.Values)
            {
                break;
            }

            // "Lieferant: | Falkner GmbH" may be wide enough for a narrow list, but the row with the names has more words
            if (best < 0 ? verdict != Verdict.Narrow : verdict == Verdict.Names && Words(i) > Words(best))
            {
                best = i;
            }
        }

        return best < 0 ? 0 : _rows[best].Number;
    }

    private Verdict Judge(int row)
    {
        var types = _types[row];
        if (Filled(row) * 10 < _width * 6)
        {
            return Verdict.Narrow;
        }

        var last = Math.Min(_rows.Count - 1, row + RowsBelow);
        if (last == row)
        {
            return Array.Exists(types, type => type is not (CellType.Blank or CellType.Word or CellType.Code)) ? Verdict.Values : Verdict.Unclear;
        }

        int names = 0, values = 0, perhapsValues = 0, strange = 0;
        var first = Array.FindIndex(types, type => type != CellType.Blank);
        for (var column = 0; column < types.Length; column++)
        {
            var type = types[column];
            var below = Below(row, last, column);
            switch (type)
            {
                case CellType.Blank:
                    break;

                // a price, an EAN or a yes is never the name of a column; above words it belongs to a title: "Mindestbestellwert | 50 €"
                case CellType.Amount or CellType.LongNumber or CellType.YesNo:
                    var isTitle = below?.Type is CellType.Word or CellType.Code;
                    values += isTitle ? 0 : 1;
                    strange += isTitle ? 1 : 0;
                    break;

                case CellType.Word when below is not null && below.Value.Type != CellType.Word:
                case CellType.Code when below is not null && below.Value.Type is not (CellType.Word or CellType.Code):
                    names++;
                    break;

                case CellType.Code when below is not null && below.Value.Type == CellType.Code:
                    values += CellTypes.Shape(_rows[row].Cells[column].AsText()) == below.Value.Shape ? 1 : 0;
                    break;

                // 1 | 10 | 50 are quantities above prices or values above values; a number in the first column is an article
                case CellType.Whole when below?.Type is CellType.Whole or CellType.LongNumber:
                    values += column == first ? 1 : 0;
                    perhapsValues++;
                    break;

                case CellType.Date or CellType.Measure:
                    values += below?.Type == type ? 1 : 0;
                    break;
            }
        }

        return values > 0 ? Verdict.Values
            : strange > 0 ? Verdict.Narrow
            : names > 0 || (perhapsValues > 0 && Rises(row) && !Enumerable.Range(row + 1, last - row).Any(Rises)) ? Verdict.Names
            : perhapsValues > 0 ? Verdict.Values
            : Verdict.Unclear;
    }

    /// <summary>What most of the cells below look like, null when they have nothing in common.</summary>
    private (CellType Type, string Shape)? Below(int row, int last, int column)
    {
        var cells = Enumerable.Range(row + 1, last - row).Where(i => column < _types[i].Length && _types[i][column] != CellType.Blank).ToList();
        if (cells.Count == 0)
        {
            return null;
        }

        var most = cells.GroupBy(i => (Type: _types[i][column], Shape: _types[i][column] == CellType.Code ? CellTypes.Shape(_rows[i].Cells[column].AsText()) : string.Empty)).MaxBy(group => group.Count())!;
        if (most.Count() * 10 >= cells.Count * 6)
        {
            return most.Key;
        }

        // 5 and 12,50 are both numbers
        var numbers = cells.Count(i => _types[i][column] is CellType.Whole or CellType.Amount or CellType.Measure or CellType.LongNumber);
        return numbers * 10 >= cells.Count * 6 ? (CellType.Amount, string.Empty) : null;
    }

    /// <summary>36 | 38 | 40: at least three numbers, each bigger than the one before.</summary>
    private bool Rises(int row)
    {
        var numbers = Enumerable.Range(0, _types[row].Length).Where(i => _types[row][i] == CellType.Whole)
            .Select(i => Rules.Comparer.AmountOf(_rows[row].Cells[i], ColumnStyle.Default)?.Number ?? 0).ToList();
        return numbers.Count >= 3 && numbers.Zip(numbers.Skip(1), (left, right) => left < right).All(rises => rises);
    }

    private int Filled(int row) => _types[row].Count(type => type != CellType.Blank);

    private int Words(int row) => _types[row].Count(type => type is CellType.Word or CellType.Code);
}
