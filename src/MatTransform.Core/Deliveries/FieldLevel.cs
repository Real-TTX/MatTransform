using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>What a field looks like over all articles that go out. The next list of the supplier is compared with it.</summary>
/// <param name="Filled">In how many articles it has a value. A price of nothing is none.</param>
/// <param name="Price">Where the prices lie. It is the geometric mean: one article for 20,000 moves it no more than one for 20.</param>
/// <param name="Always">It has another value in every list, like a stock: once it had one in half of the articles, and since then in a quarter of them at least.</param>
/// <param name="Only">The value, when all articles have the same one. Nothing for a price.</param>
/// <param name="Broken">Texts that were damaged before the file was written.</param>
public sealed record FieldLevel(string Field, int Filled, double? Price = null, bool Always = false, string? Only = null, BrokenText? Broken = null);

/// <param name="Articles">In how many.</param>
/// <param name="Example">The first one.</param>
public sealed record BrokenText(int Articles, string Example);

/// <summary>Counts it while the rows go by.</summary>
internal sealed class FieldLevels(IReadOnlyList<TargetField> fields)
{
    private readonly OneLevel[] _levels = [.. fields.Select(field => field.Type == FieldType.Money ? (OneLevel)new PriceLevel() : new ValueLevel())];

    public void Add(ResultRow row)
    {
        for (var i = 0; i < _levels.Length; i++)
        {
            _levels[i].Add(row.Values[i]);
        }
    }

    public IReadOnlyList<FieldLevel> Result => [.. fields.Select((one, i) => _levels[i].Of(one.Id))];

    private abstract class OneLevel
    {
        protected int Filled { get; set; }

        public abstract void Add(Value value);

        public abstract FieldLevel Of(string field);
    }

    private sealed class PriceLevel : OneLevel
    {
        private double _logs;

        public override void Add(Value value)
        {
            if (value is { Kind: ValueKind.Number, Number: > 0 })
            {
                Filled++;
                _logs += Math.Log((double)value.Number);
            }
        }

        public override FieldLevel Of(string field) => new(field, Filled, Filled > 0 ? Math.Exp(_logs / Filled) : null);
    }

    private sealed class ValueLevel : OneLevel
    {
        private const int LongestText = 100;
        private string? _only;
        private bool _isSeveral;
        private int _broken;
        private string _example = "";

        public override void Add(Value value)
        {
            if (value.IsBlank)
            {
                return;
            }

            Filled++;
            if (!_isSeveral)
            {
                var text = value.Kind == ValueKind.Date ? Value.Of(value.Date.Date).AsText() : value.AsText(); // a list that was written in one night has one day and not one second
                _only ??= text;
                _isSeveral = _only != text;
            }

            if (value.Kind == ValueKind.Text && BrokenLetters.Find(value.AsText()) is { } word && _broken++ == 0)
            {
                _example = word;
            }
        }

        public override FieldLevel Of(string field) => new(field, Filled, Only: _isSeveral || _only is null ? null : CleanText.Cut(_only, LongestText), Broken: _broken == 0 ? null : new BrokenText(_broken, CleanText.Cut(_example, LongestText)));
    }
}
