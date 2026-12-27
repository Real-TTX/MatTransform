using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>What a field looks like over all articles that go out. The next list of the supplier is compared with it.</summary>
/// <param name="Filled">In how many articles it has a value. A price of nothing is none.</param>
/// <param name="Price">Where the prices lie. It is the geometric mean: one article for 20,000 moves it no more than one for 20.</param>
/// <param name="Changed">In what part of the known articles it had another value than in the list before: most of a stock changes every time. Nothing without a list before.</param>
public sealed record FieldLevel(string Field, int Filled, double? Price = null, double? Changed = null);

/// <summary>Counts it while the rows go by.</summary>
internal sealed class FieldLevels(IReadOnlyList<TargetField> fields)
{
    private readonly int[] _filled = new int[fields.Count];
    private readonly double[] _logs = new double[fields.Count];

    public void Add(ResultRow row)
    {
        for (var i = 0; i < _filled.Length; i++)
        {
            var value = row.Values[i];
            if (fields[i].Type != FieldType.Money)
            {
                _filled[i] += value.IsBlank ? 0 : 1;
            }
            else if (value is { Kind: ValueKind.Number, Number: > 0 })
            {
                _filled[i]++;
                _logs[i] += Math.Log((double)value.Number);
            }
        }
    }

    public IReadOnlyList<FieldLevel> Result => [.. fields.Select((one, i) => new FieldLevel(one.Id, _filled[i], one.Type == FieldType.Money && _filled[i] > 0 ? Math.Exp(_logs[i] / _filled[i]) : null))];
}
