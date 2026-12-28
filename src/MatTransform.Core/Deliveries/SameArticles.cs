using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>A price in both lists, with what stands beside it.</summary>
internal sealed record PricePair(string Article, decimal Before, string UnitBefore, decimal Now, string UnitNow)
{
    public decimal Ratio => Now / Before;

    /// <summary>How far it has gone, up or down.</summary>
    public decimal Step => Math.Max(Ratio, 1 / Ratio);
}

/// <summary>
/// Looks for the articles of the last list in this one. Two suppliers can send files with the same headings, and only the articles tell whose it is. What is found also shows what has become of its
/// values.
/// </summary>
internal sealed class SameArticles
{
    private readonly IReadOnlyList<TargetField> _fields;
    private readonly ArticleSample _last;
    private readonly Func<ResultRow, int, string> _unitOf;
    private readonly IReadOnlyList<int> _key;
    private readonly ResultRow?[] _now;
    private readonly bool[] _renumbered;
    private readonly Dictionary<ulong, Rows> _known = [];

    /// <summary>The known articles by their number without the zeros in front, and by each field that names one as well.</summary>
    private readonly Dictionary<string, int> _withoutZeros = new(StringComparer.Ordinal);
    private readonly List<(int Field, Dictionary<string, int> Articles)> _named = [];

    /// <summary>Articles that could have been among those of the last list and were not.</summary>
    private readonly HashSet<ulong> _others = [];
    private readonly ulong _limit;

    public SameArticles(IReadOnlyList<TargetField> fields, ArticleSample last, Func<ResultRow, int, string> unitOf)
    {
        (_fields, _last, _unitOf) = (fields, last, unitOf);
        _key = PlacesOf(fields, last.Key);
        (_now, _renumbered) = (new ResultRow?[last.Rows.Count], new bool[last.Rows.Count]);
        if (_key.Count == 0)
        {
            return;
        }

        var telling = last.Telling.Select(id => (Field: Place(id), At: last.Fields.Index().First(one => one.Item == id).Index + 1)).Where(one => one.Field >= 0).ToList();
        _named.AddRange(telling.Select(one => (one.Field, new Dictionary<string, int>(StringComparer.Ordinal))));
        foreach (var (at, row) in last.Rows.Index())
        {
            var hash = StableHash.Of(row[0]!);
            _limit = Math.Max(_limit, hash);
            _known[hash] = _known.TryGetValue(hash, out var same) ? same with { Count = same.Count + 1 } : new Rows(at, 1, 0);
            _withoutZeros.TryAdd(WithoutZeros(row[0]!), at);
            foreach (var (place, one) in telling.Index())
            {
                if (row[one.At] is { } value)
                {
                    _named[place].Articles.TryAdd(value, at);
                }
            }
        }

        _limit = last.IsWhole ? ulong.MaxValue : _limit;
    }

    /// <summary>The places of the fields; none when one of them is gone.</summary>
    public static IReadOnlyList<int> PlacesOf(IReadOnlyList<TargetField> fields, IReadOnlyList<string> ids) =>
        ids.Select(id => fields.Index().Where(one => one.Item.Id == id).Select(one => one.Index).FirstOrDefault(-1)).ToList() is var places && places.Contains(-1) ? [] : places;

    /// <summary>The articles of the last list that can be looked for. None when nothing tells one from another.</summary>
    public int Known => _key.Count == 0 ? 0 : _now.Length;

    public int Found { get; private set; }

    /// <summary>Articles that are gone and came back under another number.</summary>
    public int Renumbered => _renumbered.Index().Count(one => one.Item && _now[one.Index] is null);

    /// <summary>Whether an article with this number stands in this list and stood in the last one nowhere. Of a long list that is only known for some.</summary>
    public bool IsNew(string number) => _key.Count > 0 && StableHash.Of(number) is var hash && hash <= _limit && !_known.ContainsKey(hash);

    /// <summary>What part of the articles of this list was in the last one too.</summary>
    public double Share => Found == 0 ? 0 : (double)Found / (Found + _others.Count);

    /// <param name="row">Any row of the result, also one that stays out: its article is in the list all the same.</param>
    public void Add(ResultRow row)
    {
        if (_key.Count == 0 || ArticleKey.Of(row, _key) is not { } key)
        {
            return;
        }

        var hash = StableHash.Of(key);
        if (_known.TryGetValue(hash, out var rows))
        {
            if (rows.Found < rows.Count)
            {
                _now[rows.First + rows.Found] = row;
                _known[hash] = rows with { Found = rows.Found + 1 };
                Found++;
            }

            return;
        }

        if (hash <= _limit)
        {
            _others.Add(hash);
        }

        if (_withoutZeros.TryGetValue(WithoutZeros(key), out var at))
        {
            _renumbered[at] = true;
        }

        foreach (var (field, articles) in _named)
        {
            if (!row.Values[field].IsBlank && articles.TryGetValue(StableHash.Short(ArticleKey.Text(row.Values[field])), out var same))
            {
                _renumbered[same] = true;
            }
        }
    }

    /// <summary>Of the articles that were found, those that are called something else now in every respect, and how many there are with something to compare.</summary>
    public (int Other, int Compared) Names()
    {
        var telling = _last.Telling.Select(Values).ToList();
        var (others, compared) = (0, 0);
        for (var i = 0; i < _now.Length; i++)
        {
            var pairs = telling.Select(values => values[i]).OfType<(string Before, string Now)>().ToList();
            compared += pairs.Count > 0 ? 1 : 0;
            others += pairs.Count > 0 && pairs.TrueForAll(pair => pair.Before != pair.Now) ? 1 : 0;
        }

        return (others, compared);
    }

    /// <summary>The articles that have another value in this field, and those that have one in both lists.</summary>
    public (int Changed, int Compared) Changes(string field)
    {
        var pairs = Values(field).OfType<(string Before, string Now)>().ToList();
        return (pairs.Count(pair => pair.Before != pair.Now), pairs.Count);
    }

    /// <summary>The prices of all articles that have one in both lists and go out.</summary>
    public IReadOnlyList<PricePair> Prices(string field)
    {
        var place = Place(field);
        return _last.PlaceOf(field) is not { } at ? [] : [.. _now.Index().Where(one => one.Item is { HeldBack: false } now && now.Values[place] is { Kind: ValueKind.Number, Number: > 0 }).Select(one => Pair(_last.Rows[one.Index], one.Item!)).OfType<PricePair>()];

        PricePair? Pair(IReadOnlyList<string?> before, ResultRow now) => ArticleSample.PriceOf(before[at]) is var (price, unit) ? new(before[0]!, price, unit, now.Values[place].Number, _unitOf(now, place)) : null;
    }

    /// <summary>The first article that had nothing in this field and has something now.</summary>
    public ArticleExample? Filled(string field)
    {
        var (at, place) = (_last.PlaceOf(field), Place(field));
        return at is { } column && place >= 0 ? _now.Index().Where(one => one.Item is { HeldBack: false } now && !now.Values[place].IsBlank && _last.Rows[one.Index][column] is null).Select(one => ArticleExample.Of(_last.Rows[one.Index][0]!, one.Item!.Values[place])).FirstOrDefault() : null;
    }

    /// <summary>What a field held and holds, for each article of the last list; nothing where one of the two is empty.</summary>
    private (string Before, string Now)?[] Values(string field)
    {
        var (at, place) = (_last.PlaceOf(field), Place(field));
        return [.. _now.Select((now, i) => at is { } column && place >= 0 && now is not null && !now.Values[place].IsBlank && _last.Rows[i][column] is { } before ? (before, StableHash.Short(ArticleKey.Text(now.Values[place]))) : ((string, string)?)null)];
    }

    private int Place(string field) => _fields.Index().Where(one => one.Item.Id == field).Select(one => one.Index).FirstOrDefault(-1);

    private static string WithoutZeros(string key) => key.Contains('\n', StringComparison.Ordinal) ? string.Join('\n', key.Split('\n').Select(part => part.TrimStart('0'))) : key.TrimStart('0');

    /// <summary>The rows of one number: where they begin, how many there are, and how many of them were found.</summary>
    private readonly record struct Rows(int First, int Count, int Found);
}
