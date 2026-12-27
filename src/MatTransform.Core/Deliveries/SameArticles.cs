using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>
/// Looks for the first articles of the last list in this one. Two suppliers can send files with the same headings, and only the articles tell whose it is. What is found also shows what has become of
/// its prices.
/// </summary>
internal sealed class SameArticles
{
    private readonly IReadOnlyList<TargetField> _fields;
    private readonly IReadOnlyList<ResultRow> _before;
    private readonly Dictionary<string, int> _places = new(StringComparer.OrdinalIgnoreCase);
    private readonly ResultRow?[] _now;
    private readonly int _key;

    public SameArticles(IReadOnlyList<TargetField> fields, ResultSample last)
    {
        (_fields, _before, _key) = (fields, last.For(fields), -1);
        _key = Telling().FirstOrDefault(-1);
        _now = new ResultRow?[_before.Count];
        if (_key >= 0)
        {
            foreach (var (place, row) in _before.Index().Where(one => !one.Item.Values[_key].IsBlank))
            {
                _places.TryAdd(Text(row.Values[_key]), place);
            }
        }
    }

    /// <summary>The different articles of the last list that can be looked for. None when no field tells one from another.</summary>
    public int Known => _places.Count;

    public int Found { get; private set; }

    /// <param name="row">Any row of the result, also one that stays out: its article is in the list all the same.</param>
    public void Add(ResultRow row)
    {
        if (Found < Known && !row.Values[_key].IsBlank && _places.TryGetValue(Text(row.Values[_key]), out var place) && _now[place] is null)
        {
            _now[place] = row;
            Found++;
        }
    }

    /// <summary>Of the articles that were found, those that are called something else now, and how many there are with something to compare.</summary>
    public (int Other, int Compared) Names()
    {
        var telling = Telling().Where(field => field != _key).ToList();
        var pairs = Pairs().Select(pair => telling.Where(field => !pair.Before.Values[field].IsBlank && !pair.Now.Values[field].IsBlank).Select(field => Text(pair.Before.Values[field]).Equals(Text(pair.Now.Values[field]), StringComparison.OrdinalIgnoreCase)).ToList())
            .Where(same => same.Count > 0).ToList();
        return (pairs.Count(same => !same.Contains(true)), pairs.Count);
    }

    /// <summary>How many times the old price the new one is, for every article that has both. The smallest first.</summary>
    public IReadOnlyList<decimal> Ratios(string field)
    {
        var place = _fields.Index().First(one => one.Item.Id == field).Index;
        return [.. Pairs().Where(pair => !pair.Now.HeldBack && IsPrice(pair.Before.Values[place]) && IsPrice(pair.Now.Values[place])).Select(pair => pair.Now.Values[place].Number / pair.Before.Values[place].Number).Order()];
    }

    private IEnumerable<(ResultRow Before, ResultRow Now)> Pairs() => _now.Index().Where(one => one.Item is not null).Select(one => (_before[one.Index], one.Item!));

    /// <summary>The texts and numbers that are different in most articles, the required ones first. The name of the supplier or of a brand tells nothing.</summary>
    private IEnumerable<int> Telling() => _fields.Index().Where(one => one.Item.Type is FieldType.Text or FieldType.Gtin && IsTelling(one.Index))
        .OrderByDescending(one => one.Item.Required).ThenByDescending(one => one.Item.Type == FieldType.Gtin && !one.Item.Required).Select(one => one.Index);

    private bool IsTelling(int field)
    {
        var values = _before.Select(row => row.Values[field]).Where(value => !value.IsBlank).Select(Text).ToList();
        return values.Count > 0 && values.Count * 2 >= _before.Count && values.Distinct(StringComparer.OrdinalIgnoreCase).Count() * 2 >= values.Count + 1;
    }

    private static bool IsPrice(Value value) => value is { Kind: ValueKind.Number, Number: > 0 };

    private static string Text(Value value) => value.AsText().Trim();
}
