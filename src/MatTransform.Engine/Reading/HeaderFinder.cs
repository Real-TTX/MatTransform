namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the row with the names. Words that everybody writes above columns make a row the header, whatever stands below it. Without such a row each one is compared with
/// the rows below it: a name is a word above numbers or above article numbers, a value looks like the values below it.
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
    public static int Find(List<RawRow> rows)
    {
        var finder = new HeaderFinder(rows);
        var row = finder.ByKnownNames() ?? finder.ByComparing();
        return row is { } found ? rows[found].Number : 0;
    }

    /// <summary>The row with the most known names. When "Artikel | Preise" stands right above "Nr | netto", the lower one belongs to the values.</summary>
    private int? ByKnownNames()
    {
        int? best = null;
        var most = -1;
        for (var i = 0; i < _rows.Count; i++)
        {
            var isBelow = best == i - 1;
            if (IsHeader(i, isBelow, out var names) && (names > most || (names == most && isBelow)) && !HasArticlesAbove(i))
            {
                (best, most) = (i, names);
            }
        }

        return best;
    }

    private int? ByComparing()
    {
        int? best = null;
        for (var i = 0; i < _rows.Count; i++)
        {
            var verdict = Judge(i);
            if (verdict == Verdict.Values)
            {
                break;
            }

            // "Lieferant: | Falkner GmbH" may be wide enough for a narrow list, but the row with the names has more words
            if (best is { } other ? verdict == Verdict.Names && Words(i) > Words(other) : verdict != Verdict.Narrow)
            {
                best = i;
            }
        }

        return best;
    }

    /// <param name="isBelow">The row right above it has known names, too.</param>
    /// <param name="known">How many different known names stand in the row.</param>
    private bool IsHeader(int row, bool isBelow, out int known)
    {
        var cells = Enumerable.Range(0, _types[row].Length).Where(i => _types[row][i] != CellType.Blank).ToList();
        var names = cells.Where(i => _types[row][i] is CellType.Word or CellType.Code && KnownNames.Contains(Text(row, i))).ToList();
        var numbers = cells.Where(i => _types[row][i] is CellType.Whole or CellType.Amount).ToList();
        known = names.Select(i => Text(row, i)).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        // nothing in the corner of a table: such a row has no article number
        var hasCorner = cells[0] > 0 && _types.Skip(row + 1).Any(below => below[0] != CellType.Blank);

        // sizes and quantities rise; any other price or number is one of an article, unless the row has nothing but names and whole numbers: Nr | Text | 2027 | 2026
        var rises = Rises(row, numbers);
        var isArticle = _types[row].Contains(CellType.LongNumber) || (!hasCorner && !names.Contains(cells[0]) && Likeness(row, row) > 1)
            || !(numbers.Count == 0 || rises || (names.Count + numbers.Count == cells.Count && names.Count > 1 && !_types[row].Contains(CellType.Amount)));

        // Modell | 36 | 38 | 40, also with nothing in the corner
        var isSizes = rises && names.Count + numbers.Count == cells.Count && (names.Count > 0 || hasCorner);
        return !isArticle && (known > 2 || (known == 2 && (isBelow || Words(row) <= 4)) || isSizes);
    }

    /// <summary>A header with articles above it is only the repeated one of the next page. A line or two of a title look like articles when those begin with a word.</summary>
    private bool HasArticlesAbove(int row) =>
        Enumerable.Range(0, row).Where(above => Filled(above) * 10 >= _width * 6 && Judge(above) == Verdict.Values).Sum(above => Likeness(above, row)) > 1;

    /// <summary>How much the first cell of a row looks like the cells below another one: 2 for A4711 and A4712 or for two numbers, 1 for two words, which proves little.</summary>
    private int Likeness(int row, int above)
    {
        var column = Array.FindIndex(_types[row], type => type != CellType.Blank);
        var last = Math.Min(_rows.Count - 1, above + RowsBelow);
        return column >= 0 && last > above && Below(above, last, column) is { } below && LooksLike(row, column, below) ? below.Type == CellType.Word ? 1 : 2 : 0;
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
                    var isValue = CellTypes.IsInsteadOfPrice(Text(row, column)) || !Text(row, column).Any(char.IsLetter);
                    values += isValue ? 1 : 0;
                    names += isValue ? 0 : 1;
                    break;

                // a number above prices may be a quantity or a year
                case CellType.Whole when below?.Type == CellType.Amount:
                    perhapsValues++;
                    break;

                case CellType.Code or CellType.Whole or CellType.Date or CellType.Measure:
                    values += below is not null && LooksLike(row, column, below.Value) ? 1 : 0;
                    break;
            }
        }

        return values > 0 ? Verdict.Values
            : strange > 0 ? Verdict.Narrow
            : names > 0 ? Verdict.Names
            : perhapsValues > 0 && !Rises(row, [.. Enumerable.Range(0, types.Length).Where(i => types[i] == CellType.Whole)]) ? Verdict.Values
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

        var most = cells.GroupBy(i => (Type: _types[i][column], Shape: _types[i][column] == CellType.Code ? CellTypes.Shape(Text(i, column)) : string.Empty)).MaxBy(group => group.Count())!;
        if (most.Count() * 10 >= cells.Count * 6)
        {
            return most.Key;
        }

        // 5 and 12,50 are both numbers
        var numbers = cells.Count(i => CellTypes.IsNumber(_types[i][column]));
        if (numbers * 10 >= cells.Count * 6)
        {
            return (CellType.Amount, string.Empty);
        }

        // 4711, KH-12 and BX9 are all article numbers
        return column == 0 && cells.Count(i => CellTypes.CouldBeArticle(Text(i, column))) * 10 >= cells.Count * 6 ? (CellType.Code, string.Empty) : null;
    }

    private bool LooksLike(int row, int column, (CellType Type, string Shape) below) => _types[row][column] switch
    {
        CellType.Code when below.Type == CellType.Code && CellTypes.Shape(Text(row, column)) == below.Shape => true,
        CellType.Code or CellType.Whole when column == 0 && below.Type == CellType.Code => !below.Shape.Contains(' ') && CellTypes.CouldBeArticle(Text(row, column)),
        CellType.Whole => below.Type is CellType.Whole or CellType.LongNumber,
        var type => below.Type == type,
    };

    /// <summary>36 | 38 | 40, or 0,5 | 1,0 | 2,5: at least two numbers, each bigger than the one before.</summary>
    private bool Rises(int row, List<int> cells)
    {
        var numbers = cells.ConvertAll(i => Rules.Comparer.AmountOf(_rows[row].Cells[i], style: null)?.Number ?? 0);
        return numbers.Count > 1 && numbers.Zip(numbers.Skip(1), (left, right) => left < right).All(rises => rises);
    }

    private string Text(int row, int column) => _rows[row].Cells[column].AsText().Trim();

    private int Filled(int row) => _types[row].Count(type => type != CellType.Blank);

    private int Words(int row) => _types[row].Count(type => type is CellType.Word or CellType.Code);
}
