namespace MatTransform.Engine.Reading;

/// <summary>
/// Finds the row with the names. It goes down the first rows. A row has names when words stand above numbers or above article numbers, or when they are the words everybody
/// writes above columns. As soon as a table stands below such a row, that one is the header: a later one belongs to the next page or to another table.
/// </summary>
internal sealed class HeaderFinder
{
    private const int RowsBelow = 20;

    private readonly List<RawRow> _rows;
    private readonly List<CellType[]> _types;
    private readonly int _width;

    /// <summary>Where the articles begin. Some lists leave a margin on the left.</summary>
    private readonly int _firstColumn;

    /// <summary>The best row so far, how many known names it has when it is a header by its words, and how many articles stand below it.</summary>
    private int? _best;
    private int _known;
    private int _articles;

    private HeaderFinder(List<RawRow> rows)
    {
        _rows = rows;
        _types = rows.ConvertAll(row => Array.ConvertAll(row.Cells, CellTypes.Of));

        // a single row with too many cells is no measure, two of them are
        _width = Enumerable.Range(0, rows.Count).Select(Filled).OrderDescending().Take(2).Last();
        _firstColumn = Enumerable.Range(0, rows.Count).Where(IsWide).GroupBy(FirstFilled).MaxBy(group => group.Count())!.Key;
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
    public static int Find(List<RawRow> rows) => new HeaderFinder(rows).Find() is { } found ? rows[found].Number : 0;

    private int? Find()
    {
        var hasValues = false;
        for (var i = 0; i < _rows.Count && _articles < 2; i++)
        {
            if (_best is { } above && IsMergedWith(above, i))
            {
                _best = FillsEmptyNames(above, i) ? i : above;
                continue;
            }

            var known = KnownNamesIn(i);
            var verdict = Judge(i);
            var isBetter = _best is { } best ? IsBetter(i, known, verdict, best, hasValues)
                : known > 0 ? !HasArticlesAbove(i)
                : !hasValues && verdict is Verdict.Names or Verdict.Unclear;
            if (isBetter)
            {
                (_best, _known, _articles) = (i, known, 0);
                continue;
            }

            hasValues |= verdict == Verdict.Values;
            _articles += _best is { } header && IsArticleOf(header, i) ? 1 : 0;
        }

        return _best;
    }

    /// <summary>
    /// Whether a row takes the place of the best one above it. When there is a row with values between them, that one has to be the end of a title, "Falkner | 01.01.2027" below
    /// "Lieferant | Datum": a title has no price, and its names do not come again.
    /// </summary>
    private bool IsBetter(int row, int known, Verdict verdict, int best, bool hasValues)
    {
        if (_articles > 0)
        {
            return !Array.Exists(_rows[best].Cells, cell => ValueName.Of(cell.AsText()).IsPrice) && !HasAllNamesOf(best, row) && (known > _known || (verdict == Verdict.Names && Words(row) > Words(best)));
        }

        // "Artikel | Preise" right above "Nr | netto" only names groups of columns
        var isBelow = best == row - 1;
        return known > 0 || _known > 0
            ? known > _known || (known == _known && (isBelow || Words(row) > Words(best))) || (isBelow && verdict == Verdict.Names && Words(row) >= Words(best) * 2)
            : !hasValues && verdict == Verdict.Names && Words(row) > Words(best);
    }

    /// <summary>
    /// Below known names every row is an article that fills most of the columns. Other names may be a title with several cells, so there a row has to look like the ones below it,
    /// and a column without a name speaks against them.
    /// </summary>
    private bool IsArticleOf(int header, int row) => _known > 0
        ? Filled(row) * 10 >= Filled(header) * 6
        : Filled(header) >= _width && IsWide(row) && HasCellLikeBelow(row);

    /// <summary>A cell of the header that is merged over two or three rows: all of them belong to it.</summary>
    private bool IsMergedWith(int header, int row) =>
        _rows[row].FromAbove is { } above && (above.Values.Contains(_rows[header].Number) || _rows[header].FromAbove?.Values.Any(above.Values.Contains) == true);

    /// <summary>S, M and L below a "Preis" that is merged across: here the lower row has the names. With a unit below each name it has not.</summary>
    private bool FillsEmptyNames(int header, int row) => Enumerable.Range(0, _types[row].Length).Any(i =>
        _types[row][i] != CellType.Blank && !_rows[row].FromAbove!.ContainsKey(i) && !KnownNames.IsUnit(Text(row, i)) && (i >= _types[header].Length || _types[header][i] == CellType.Blank));

    private bool HasAllNamesOf(int header, int row)
    {
        var names = _rows[row].Cells.Select(cell => cell.AsText().Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _rows[header].Cells.All(cell => cell.IsBlank || names.Contains(cell.AsText().Trim()));
    }

    /// <summary>How many different known names stand in the row, 0 when its words do not make it a header.</summary>
    private int KnownNamesIn(int row)
    {
        var types = _types[row];
        var cells = Enumerable.Range(0, types.Length).Where(i => types[i] != CellType.Blank).ToList();
        var names = cells.FindAll(i => types[i] is CellType.Word or CellType.Code && KnownNames.Contains(Text(row, i)));
        var numbers = cells.FindAll(i => types[i] is CellType.Whole or CellType.Amount);
        var known = names.Select(i => Text(row, i)).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        // nothing in the corner of a table: such a row has no article number
        var hasCorner = cells[0] > 0 && _types.Skip(row + 1).Any(below => below[0] != CellType.Blank);
        var beginsLikeArticle = !hasCorner && !names.Contains(cells[0]) && Likeness(row, row) > 1;
        if (types.Contains(CellType.LongNumber) || beginsLikeArticle)
        {
            return 0;
        }

        // Preis above numbers leaves no doubt, whatever stands beside it
        if (IsWide(row) && !Array.Exists(types, type => type is CellType.Amount or CellType.Date) && names.Exists(i => !IsInsteadOfPrice(row, i) && Below(row, i) is { } below && CellTypes.IsNumber(below.Type)))
        {
            return known;
        }

        // with numbers and nothing below them it is an article as well
        var hasOnlyBoth = names.Count + numbers.Count == cells.Count;
        var areYears = hasOnlyBoth && known > 1 && numbers.TrueForAll(i => types[i] == CellType.Whole);
        if (numbers.Count > 0 && (row == _rows.Count - 1 || !(areYears || AreSizes(row, numbers, isFirst: true))))
        {
            return 0;
        }

        // Modell | 36 | 38 | 40, also with nothing in the corner. "Typ 1 | 36 | 38" is an article.
        var isOneName = names.Count == 1 ? !Text(row, names[0]).Any(char.IsAsciiDigit) : names.Count == 0 && hasCorner;
        return known > 2 || (known == 2 && (cells.Count(i => Text(row, i).Any(char.IsLetter)) <= 4 || _best == row - 1)) ? known
            : hasOnlyBoth && isOneName && AreSizes(row, numbers, isFirst: _best is null) ? 1
            : 0;
    }

    /// <summary>"Tagespreis" is the name of the column beside "Ware", but beside "Äpfel" it is the price of the first article.</summary>
    private bool IsInsteadOfPrice(int row, int column) =>
        CellTypes.IsInsteadOfPrice(Text(row, column))
        && !(KnownNames.Contains(Text(row, column)) && Enumerable.Range(0, _types[row].Length).Any(i => i != column && KnownNames.Contains(Text(row, i))));

    /// <summary>
    /// Sizes and quantities rise: 36 | 38 | 40, or 1,00 | 10,00 | 50,00. The dealer's price and the one of the shop rise as well, but then they do so in every row.
    /// </summary>
    /// <param name="isFirst">No other row can be the header, so whole numbers are enough.</param>
    private bool AreSizes(int row, List<int> columns, bool isFirst) =>
        Rises(row, columns, orStays: false) && ((isFirst && columns.TrueForAll(i => _types[row][i] == CellType.Whole)) || !RowsBelowRise(row, columns));

    private bool RowsBelowRise(int row, List<int> columns)
    {
        var below = Enumerable.Range(row + 1, Math.Min(_rows.Count - 1 - row, RowsBelow)).Where(i => columns.TrueForAll(column => NumberAt(i, column) is not null)).ToList();
        return below.TrueForAll(i => Rises(i, columns, orStays: true));
    }

    private bool Rises(int row, List<int> columns, bool orStays)
    {
        var numbers = columns.ConvertAll(i => NumberAt(row, i) ?? 0);
        return numbers.Count > 1 && numbers.Zip(numbers.Skip(1), (left, right) => left < right || (orStays && left == right)).All(rises => rises);
    }

    private decimal? NumberAt(int row, int column) =>
        column < _types[row].Length && _types[row][column] is CellType.Whole or CellType.Amount ? Rules.Comparer.AmountOf(_rows[row].Cells[column], style: null)?.Number : null;

    /// <summary>The file starts without names, and this is only the header of the next page. A line or two of a title look like articles when those begin with a word.</summary>
    private bool HasArticlesAbove(int row) =>
        Enumerable.Range(0, row).Where(above => IsWide(above) && HasCellLikeBelow(above)).Sum(above => Likeness(above, row)) > 1;

    /// <summary>
    /// How much the first cell of a row looks like the cells below another one: 2 for A4711 and A4712 or for two numbers, 1 for two words, which proves little, and also when these
    /// cells have nothing in common.
    /// </summary>
    private int Likeness(int row, int above)
    {
        var column = FirstFilled(row);
        return column < 0 || above == _rows.Count - 1 ? 0
            : Below(above, column) is not { } below ? 1
            : !LooksLike(row, column, below) ? 0
            : below.Type == CellType.Word ? 1 : 2;
    }

    /// <summary>A number, a date or a code looks like the ones below it. Words prove nothing.</summary>
    private bool HasCellLikeBelow(int row) =>
        Enumerable.Range(0, _types[row].Length).Any(i => _types[row][i] is not (CellType.Blank or CellType.Word) && Below(row, i) is { } below && LooksLike(row, i, below));

    private Verdict Judge(int row)
    {
        var types = _types[row];
        if (!IsWide(row))
        {
            return Verdict.Narrow;
        }

        if (row == _rows.Count - 1)
        {
            return Array.Exists(types, type => type is not (CellType.Blank or CellType.Word or CellType.Code)) ? Verdict.Values : Verdict.Unclear;
        }

        // what only counts when the row says nothing else
        int names = 0, values = 0, titles = 0, quantities = 0, missing = 0;
        for (var column = 0; column < types.Length; column++)
        {
            var type = types[column];
            var below = Below(row, column);
            switch (type)
            {
                case CellType.Blank:
                    break;

                // a price, an EAN or a yes is never the name of a column; above words it belongs to a title: "Mindestbestellwert | 50 €"
                case CellType.Amount or CellType.LongNumber or CellType.YesNo:
                    var isTitle = below?.Type is CellType.Word or CellType.Code;
                    values += isTitle ? 0 : 1;
                    titles += isTitle ? 1 : 0;
                    break;

                case CellType.Word when below is not null && below.Value.Type != CellType.Word:
                case CellType.Code when below is not null && below.Value.Type is not (CellType.Word or CellType.Code):
                    var isMissing = IsInsteadOfPrice(row, column);
                    missing += isMissing ? 1 : 0;
                    names += isMissing ? 0 : 1;
                    break;

                // a number above prices is a quantity, a year or a price without cents
                case CellType.Whole when below?.Type == CellType.Amount:
                    quantities++;
                    break;

                case CellType.Code or CellType.Whole or CellType.Date or CellType.Measure:
                    values += below is not null && LooksLike(row, column, below.Value) ? 1 : 0;
                    break;
            }
        }

        // "Preisliste | 2027" above A1 and 5 is a title, because no article number looks like that
        return values > 0 ? (Likeness(row, row) > 0 ? Verdict.Values : Verdict.Narrow)
            : titles > 0 ? Verdict.Narrow
            : names > 0 ? Verdict.Names
            : missing > 0 ? Verdict.Values
            : quantities > 0 && !Rises(row, [.. Enumerable.Range(0, types.Length).Where(i => types[i] == CellType.Whole)], orStays: false) ? Verdict.Narrow
            : Verdict.Unclear;
    }

    /// <summary>What most of the cells below look like, null when they have nothing in common.</summary>
    private (CellType Type, string Shape)? Below(int row, int column)
    {
        var cells = Enumerable.Range(row + 1, Math.Min(_rows.Count - 1 - row, RowsBelow)).Where(i => column < _types[i].Length && _types[i][column] != CellType.Blank).ToList();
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
        return column == _firstColumn && cells.Count(i => CellTypes.CouldBeArticle(Text(i, column))) * 10 >= cells.Count * 6 ? (CellType.Code, string.Empty) : null;
    }

    private bool LooksLike(int row, int column, (CellType Type, string Shape) below) => _types[row][column] switch
    {
        CellType.Code when below.Type == CellType.Code && CellTypes.Shape(Text(row, column)) == below.Shape => true,
        CellType.Code or CellType.Whole when column == _firstColumn && below.Type == CellType.Code => !below.Shape.Contains(' ') && CellTypes.CouldBeArticle(Text(row, column)),
        CellType.Code => false,
        CellType.Whole => below.Type is CellType.Whole or CellType.LongNumber,
        var type => below.Type == type,
    };

    private string Text(int row, int column) => _rows[row].Cells[column].AsText().Trim();

    /// <summary>Titles and groups fill only a few of the columns.</summary>
    private bool IsWide(int row) => Filled(row) * 10 >= _width * 6;

    private int FirstFilled(int row) => Array.FindIndex(_types[row], type => type != CellType.Blank);

    private int Filled(int row) => _types[row].Count(type => type != CellType.Blank);

    /// <summary>How much a row looks like names. A word with a digit may be one as well, but Musterweg 12 is none.</summary>
    private int Words(int row) => _types[row].Sum(type => type == CellType.Word ? 2 : type == CellType.Code ? 1 : 0);
}
