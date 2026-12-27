namespace MatTransform.Infrastructure.Workbench;

/// <summary>
/// The order of the example rows while somebody works on a field. The rows with an error stand on top when the field is opened, and there they stay: a row that jumped away as soon as its
/// error is solved would take the place where somebody is looking along.
/// </summary>
public sealed class BenchMemory
{
    private const int Most = 200;

    private readonly Lock _lock = new();
    private readonly Dictionary<(long Draft, long Person), Kept> _orders = [];
    private long _clock;

    /// <summary>The rows that were shown last, when that was the same.</summary>
    /// <param name="what">The field, its column and the spelling.</param>
    internal IReadOnlyList<int> Last(long draft, long person, string what)
    {
        lock (_lock)
        {
            return _orders.TryGetValue((draft, person), out var kept) && kept.What == what ? kept.Rows : [];
        }
    }

    /// <param name="exact">All rows were counted. An order that was made before that is only a first one.</param>
    /// <param name="wrong">The rows that have an error now.</param>
    /// <param name="fresh">The order for somebody who comes to the field now.</param>
    internal IReadOnlyList<int> Order(long draft, long person, string what, bool exact, IReadOnlyCollection<int> wrong, IReadOnlyList<int> fresh)
    {
        lock (_lock)
        {
            var known = _orders.TryGetValue((draft, person), out var kept) && kept.What == what && (kept.Exact || !exact);
            var rows = known ? kept!.Rows : fresh;
            if (wrong.Count > 0 && !rows.Any(wrong.Contains))
            {
                rows = [.. wrong, .. rows]; // errors that a change has just made
            }

            _orders[(draft, person)] = new Kept(what, rows, exact || (known && kept!.Exact), _clock++);
            if (_orders.Count > Most)
            {
                _orders.Remove(_orders.MinBy(one => one.Value.Used).Key);
            }

            return rows;
        }
    }

    private sealed record Kept(string What, IReadOnlyList<int> Rows, bool Exact, long Used);
}

/// <summary>The memory for one person at one draft.</summary>
internal sealed record PersonMemory(BenchMemory Memory, long Draft, long Person)
{
    public IReadOnlyList<int> Last(string what) => Memory.Last(Draft, Person, what);

    public IReadOnlyList<int> Order(string what, bool exact, IReadOnlyCollection<int> wrong, IReadOnlyList<int> fresh) => Memory.Order(Draft, Person, what, exact, wrong, fresh);
}
