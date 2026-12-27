using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Files;

/// <summary>
/// Single rows of an open file, to look at them again without reading it. When it gets too much, the ones that came first go. A rule may have filled the empty cells of a row from the rows above it, and
/// these are not here: so a filled row is kept beside the one of the file, together with the rules it belongs to.
/// </summary>
internal sealed class KeptRows
{
    internal const int MostRows = 5_000;
    internal const int MostCells = 200_000;

    /// <summary>Pictures as text: a row above that is not kept.</summary>
    internal const int LongestRow = 1_000_000;

    private readonly Lock _gate = new();
    private readonly Dictionary<int, Kept> _rows = [];
    private readonly Queue<int> _order = new();
    private int _cells;

    /// <param name="row">As it stands in the file.</param>
    /// <param name="filled">As the rules have left it.</param>
    /// <param name="fill">Names the rules that fill cells; nothing when there are none.</param>
    public void Add(SourceRow row, SourceRow filled, string? fill)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Cells.Count > MostCells || row.Cells.Sum(cell => cell.Kind == ValueKind.Text ? (long)cell.AsText().Length : 0) > LongestRow)
        {
            return;
        }

        var next = new Kept(row, fill is null ? row : filled, fill);
        lock (_gate)
        {
            if (_rows.TryGetValue(row.Number, out var old))
            {
                if (fill is not null)
                {
                    _rows[row.Number] = next;
                    _cells += next.Cells - old.Cells;
                }

                return;
            }

            _rows.Add(row.Number, next);
            _order.Enqueue(row.Number);
            _cells += next.Cells;
            while (_rows.Count > MostRows || _cells > MostCells)
            {
                _rows.Remove(_order.Dequeue(), out var first);
                _cells -= first!.Cells;
            }
        }
    }

    /// <summary>The row with this number as it stands in the file, when it is still there.</summary>
    public SourceRow? Find(int number)
    {
        lock (_gate)
        {
            return _rows.GetValueOrDefault(number)?.Row;
        }
    }

    /// <summary>The row as these rules leave it. Nothing when it was filled by others: nobody knows then what stands in its empty cells.</summary>
    /// <param name="fill">Names the rules that fill cells; nothing when there are none.</param>
    public SourceRow? Find(int number, string? fill)
    {
        lock (_gate)
        {
            return _rows.GetValueOrDefault(number) is not { } kept ? null : fill is null ? kept.Row : kept.Fill == fill ? kept.Filled : null;
        }
    }

    private sealed record Kept(SourceRow Row, SourceRow Filled, string? Fill)
    {
        public int Cells => Row.Cells.Count + (ReferenceEquals(Row, Filled) ? 0 : Filled.Cells.Count);
    }
}
