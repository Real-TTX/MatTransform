using System.Text.RegularExpressions;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// A comma list with prices like 12,50: the comma that divides the cells has cut them into 12 and 50. The names above the columns decide, because 10 and 25 side by side may as
/// well be the stock and the price.
/// </summary>
internal sealed partial class CutPrices(Value[] header)
{
    /// <summary>A line with more of them is noticed all the same.</summary>
    private const int MostInLine = 20;

    /// <summary>Stands for any price that was put together.</summary>
    private static readonly Value Price = Value.Of(12.5m);

    private readonly ValueName[] _names = Array.ConvertAll(header, name => ValueName.Of(name.AsText()));
    private readonly bool[] _holdsText = Array.ConvertAll(header, name => KnownNames.HoldsText(name.AsText()));

    /// <summary>The lines that fit better with their prices put together, and those that do not.</summary>
    private int _cut;
    private int _whole;

    /// <summary>Without a header: where all lines have 12 and 50 side by side, null before the first line, and where one has 12 and 05. Nothing but a price looks like that.</summary>
    private HashSet<int>? _places;
    private readonly HashSet<int> _cents = [];

    /// <summary>Nearly all of the lines that say anything say so.</summary>
    public bool AreInMost => header.Length > 0 ? _cut > _whole * 9 : _places?.Overlaps(_cents) == true;

    public void Count(Value[] cells)
    {
        if (header.Length > 0)
        {
            var isCut = AreIn(cells);
            _cut += isCut == true ? 1 : 0;
            _whole += isCut == false ? 1 : 0;
        }
        else if (cells.Length > 2 && _places is not { Count: 0 })
        {
            var places = Enumerable.Range(1, cells.Length - 2).Where(i => IsCut(cells, i)).ToList();
            _places = _places is null ? [.. places] : [.. _places.Intersect(places)];
            _cents.UnionWith(places.Where(i => cells[i + 1].AsText().Trim() is ['0', _, ..]));
        }
    }

    /// <summary>
    /// Whether the cells of a line fit the names better with some prices put together again. Null when nothing can be put together and nothing stands behind the last name.
    /// </summary>
    public bool? AreIn(Value[] cells)
    {
        if (header.Length == 0)
        {
            return AreInMost;
        }

        // the fewest misplaced values up to here, for each number of prices put together; a price takes two cells and one name
        const int Impossible = int.MaxValue / 2;
        var most = Math.Clamp(cells.Length - header.Length, 0, MostInLine);
        int[] fewest = [0, .. Enumerable.Repeat(Impossible, most)];
        var before = fewest;
        for (var i = 0; i < cells.Length; i++)
        {
            var next = new int[most + 1];
            for (var prices = 0; prices <= most; prices++)
            {
                var alone = prices > i ? Impossible : fewest[prices] + (IsMisplaced(cells[i], i - prices) ? 1 : 0);
                var together = prices == 0 || prices >= i || !IsCut(cells, i - 1) ? Impossible : before[prices - 1] + (IsMisplaced(Price, i - prices) ? 1 : 0);
                next[prices] = Math.Min(Math.Min(alone, together), Impossible);
            }

            (before, fewest) = (fewest, next);
        }

        var best = fewest.Skip(1).DefaultIfEmpty(Impossible).Min();
        return best == Impossible && cells.Skip(header.Length).All(cell => cell.IsBlank) ? null : best < fewest[0];
    }

    /// <summary>A value without a name, a word below a price or a number below "Hinweis".</summary>
    private bool IsMisplaced(Value cell, int column) => CellTypes.Of(cell) is var type and not CellType.Blank
        && (column >= header.Length || (_holdsText[column] ? CellTypes.IsNumber(type) : _names[column].IsPrice && type == CellType.Word && !CellTypes.IsInsteadOfPrice(cell.AsText())));

    private static bool IsCut(Value[] cells, int i) => CellTypes.Of(cells[i]) == CellType.Whole && Cents().IsMatch(cells[i + 1].AsText().Trim());

    /// <summary>What a comma cuts off from a price: 50 or 5 behind 12, 249.50 behind 1.</summary>
    [GeneratedRegex(@"^(?:[0-9]{1,2}|[0-9]{3}\.[0-9]+)(?:\s*(?:€|EUR))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Cents();
}
