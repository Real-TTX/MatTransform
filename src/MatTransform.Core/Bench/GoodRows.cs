using System.Text;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>Looks at the articles that go out for what no error tells: those without a price, and the letters that not every file can hold.</summary>
internal sealed class GoodRows
{
    private const int RowsToName = 10;

    /// <summary>A list in another script has thousands of signs, and nobody reads them all.</summary>
    private const int MostSigns = 200;

    private readonly IReadOnlyList<TargetField> _fields;
    private readonly HashSet<Rune>?[] _signs;
    private readonly int[] _money;
    private readonly int[] _empty;
    private readonly List<int>[] _firstEmpty;

    public GoodRows(IReadOnlyList<TargetField> fields)
    {
        _fields = fields;
        _signs = new HashSet<Rune>?[fields.Count];
        _money = [.. fields.Index().Where(field => field.Item.Type == FieldType.Money).Select(field => field.Index)];
        _empty = new int[_money.Length];
        _firstEmpty = [.. _money.Select(_ => new List<int>())];
    }

    /// <summary>For every price that is missing somewhere: in how many articles. That is a hint, they go out all the same.</summary>
    public IEnumerable<CountedFinding> WithoutPrice =>
        _money.Index().Where(one => _empty[one.Index] > 0).Select(one => new CountedFinding(Stage.Field, ProblemCode.Missing, Blocks: false, _empty[one.Index], [], HasMore: false, _firstEmpty[one.Index], _fields[one.Item].Id));

    /// <summary>The signs beyond plain ASCII that stand in the texts of a field, by the field.</summary>
    public IReadOnlyDictionary<string, string> Signs =>
        _signs.Index().Where(one => one.Item is not null).ToDictionary(one => _fields[one.Index].Id, one => string.Concat(one.Item!.Order()), StringComparer.Ordinal);

    /// <returns>Whether the row is one of the first without a price.</returns>
    public bool Add(ResultRow row)
    {
        var isFirst = false;
        for (var i = 0; i < _money.Length; i++)
        {
            if (row.Values[_money[i]].IsBlank)
            {
                _empty[i]++;
                if (_firstEmpty[i].Count < RowsToName)
                {
                    _firstEmpty[i].Add(row.Number);
                    isFirst = true;
                }
            }
        }

        for (var i = 0; i < _signs.Length; i++)
        {
            if (row.Values[i] is { Kind: ValueKind.Text } value && value.AsText() is var text && text.AsSpan().ContainsAnyExceptInRange('\0', '\x7F'))
            {
                var signs = _signs[i] ??= [];
                foreach (var sign in text.EnumerateRunes())
                {
                    if (!sign.IsAscii && signs.Count < MostSigns)
                    {
                        signs.Add(sign);
                    }
                }
            }
        }

        return isFirst;
    }
}
