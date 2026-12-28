using System.Globalization;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>Picks the articles of an <see cref="ArticleSample"/> while the rows go by: those whose number has the smallest hash. Never more than some thousand rows lie in memory.</summary>
/// <param name="kept">The places of the fields that go out.</param>
/// <param name="last">What told the articles of the last list apart.</param>
/// <param name="unitOf">What stands beside the number in the cell that a price comes from.</param>
internal sealed class ArticleSampler(IReadOnlyList<TargetField> fields, IReadOnlyList<int> kept, IReadOnlyList<int> last, Func<ResultRow, int, string> unitOf)
{
    /// <summary>So many rows of one number are compared with each other.</summary>
    private const int MostOfOne = 20;

    /// <summary>How many fields may name an article besides its key.</summary>
    private const int MostTelling = 4;

    private readonly IReadOnlyList<int> _priced = [.. kept.Where(place => fields[place].Type == FieldType.Money).OrderBy(place => fields[place].Id, StringComparer.Ordinal)];
    private readonly Dictionary<ulong, List<ResultRow>> _articles = [];
    private readonly PriorityQueue<ulong, ulong> _largest = new(Comparer<ulong>.Create((one, other) => other.CompareTo(one)));
    private readonly Dictionary<int, DistinctValues> _different = [];
    private List<ResultRow>? _first = [];
    private IReadOnlyList<int> _key = [];
    private ulong _limit = ulong.MaxValue;
    private int _rows;
    private ulong _prices;

    /// <summary>
    /// Names all articles of the list with their prices: another list has the same one only when each of its articles costs the same, whatever else stands in it, in which order, and in which kind of
    /// file. Nothing when the articles cannot be told apart.
    /// </summary>
    public string Prices => _prices == 0 ? "" : _prices.ToString("x16", CultureInfo.InvariantCulture);

    public void Add(ResultRow row)
    {
        if (_first is null)
        {
            Take(row);
            return;
        }

        _first.Add(row);
        if (_first.Count == ArticleSample.Most)
        {
            Begin();
        }
    }

    public ArticleSample Result()
    {
        Begin();
        var telling = _different.Where(one => one.Value.IsTelling).Select(one => one.Key).ToList();
        var places = kept.Union(telling).Except(_key).Order().ToList();
        return new ArticleSample(Ids(_key), Ids(telling), Ids(places), [.. _articles.OrderBy(one => one.Key).SelectMany(one => one.Value).Select(row => (IReadOnlyList<string?>)[ArticleKey.Of(row, _key), .. places.Select(place => Write(row, place))])],
            _limit == ulong.MaxValue);
    }

    private IReadOnlyList<string> Ids(IEnumerable<int> places) => [.. places.Select(place => fields[place].Id)];

    private string? Write(ResultRow row, int place)
    {
        var value = row.Values[place];
        return value.IsBlank ? null
            : fields[place].Type != FieldType.Money || value.Kind != ValueKind.Number ? StableHash.Short(ArticleKey.Text(value))
            : unitOf(row, place) is { Length: > 0 } unit ? $"{value.Number.ToString(CultureInfo.InvariantCulture)} {unit}"
            : value.Number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The first rows say what the articles are told apart by.</summary>
    private void Begin()
    {
        if (_first is not { } first)
        {
            return;
        }

        _first = null;
        _key = ArticleKey.Choose(fields, first, last);
        foreach (var place in Enumerable.Range(0, fields.Count).Except(_key).Where(place => fields[place].Type is FieldType.Text or FieldType.Gtin && DistinctValues.Of(first.Select(row => row.Values[place])).IsTelling).Take(MostTelling))
        {
            _different.Add(place, new DistinctValues());
        }

        first.ForEach(Take);
    }

    private void Take(ResultRow row)
    {
        foreach (var (place, values) in _different)
        {
            values.Add(row.Values[place]);
        }

        if (_key.Count == 0 || ArticleKey.Of(row, _key) is not { } key)
        {
            return;
        }

        _prices += StableHash.Of(string.Join('\n', _priced.Select(place => $"{fields[place].Id} {row.Values[place].AsText()} {unitOf(row, place)}").Prepend(key)));
        var hash = StableHash.Of(key);
        if (hash >= _limit)
        {
            return;
        }

        if (!_articles.TryGetValue(hash, out var same))
        {
            _articles.Add(hash, same = []);
            _largest.Enqueue(hash, hash);
        }

        if (same.Count == MostOfOne)
        {
            return;
        }

        same.Add(row);
        _rows++;
        while (_rows > ArticleSample.Most && _articles.Count > 1)
        {
            _limit = _largest.Dequeue();
            _rows -= _articles[_limit].Count;
            _articles.Remove(_limit);
        }
    }
}

/// <summary>Estimates in how many articles a field has another value, with the few smallest hashes instead of all values. Up to their number it is exact.</summary>
internal sealed class DistinctValues
{
    private const int Most = 400;

    /// <summary>The estimate is a few of a hundred off.</summary>
    private const double Nearly = 0.85;

    private readonly HashSet<ulong> _smallest = [];
    private readonly PriorityQueue<ulong, ulong> _largest = new(Comparer<ulong>.Create((one, other) => other.CompareTo(one)));
    private long _rows;
    private long _filled;

    public static DistinctValues Of(IEnumerable<Value> values)
    {
        var distinct = new DistinctValues();
        foreach (var value in values)
        {
            distinct.Add(value);
        }

        return distinct;
    }

    /// <summary>At least half of the articles have a value, and nearly every one of them has its own.</summary>
    public bool IsTelling => _filled > 0 && _filled * 2 >= _rows && Different >= _filled * Nearly;

    private double Different => _smallest.Count < Most ? _smallest.Count : (Most - 1) / (_largest.Peek() / (double)ulong.MaxValue);

    public void Add(Value value)
    {
        _rows++;
        if (value.IsBlank)
        {
            return;
        }

        _filled++;
        var hash = StableHash.Of(ArticleKey.Text(value));
        if ((_smallest.Count == Most && hash >= _largest.Peek()) || !_smallest.Add(hash))
        {
            return;
        }

        _largest.Enqueue(hash, hash);
        if (_smallest.Count > Most)
        {
            _smallest.Remove(_largest.Dequeue());
        }
    }
}
