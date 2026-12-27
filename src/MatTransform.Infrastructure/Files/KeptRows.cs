using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Files;

/// <summary>Single rows of an open file, to look at them again without reading it. When it gets too much, the ones that came first go.</summary>
internal sealed class KeptRows
{
    internal const int MostRows = 5_000;
    internal const int MostCells = 200_000;

    /// <summary>Pictures as text: a row above that is not kept.</summary>
    internal const int LongestRow = 1_000_000;

    private readonly Lock _gate = new();
    private readonly Dictionary<int, SourceRow> _rows = [];
    private readonly Queue<int> _order = new();
    private int _cells;

    public void Add(SourceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Cells.Count > MostCells || row.Cells.Sum(cell => cell.Kind == ValueKind.Text ? (long)cell.AsText().Length : 0) > LongestRow)
        {
            return;
        }

        lock (_gate)
        {
            if (!_rows.TryAdd(row.Number, row))
            {
                return;
            }

            _order.Enqueue(row.Number);
            _cells += row.Cells.Count;
            while (_rows.Count > MostRows || _cells > MostCells)
            {
                _rows.Remove(_order.Dequeue(), out var first);
                _cells -= first!.Cells.Count;
            }
        }
    }

    /// <summary>The row with this number, when it is still there.</summary>
    public SourceRow? Find(int number)
    {
        lock (_gate)
        {
            return _rows.GetValueOrDefault(number);
        }
    }
}
