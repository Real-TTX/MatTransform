using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>What has become of the prices of one field. They are compared article by article: a list with other articles than last time has another average, and no price has changed.</summary>
internal static class PriceCompare
{
    /// <summary>From here on a price is named by how many times it is the old one.</summary>
    private const decimal ManyTimes = 3;
    private const int Few = 2;

    public static IEnumerable<CheckReason> Of(DeliveryRun last, DeliveryRun run, SameArticles same, TargetField field)
    {
        var pairs = same.Prices(field.Id);
        if (Unit(field, pairs) is { } unit)
        {
            yield return unit;
        }

        var ratios = pairs.Select(pair => pair.Ratio).Order().ToList();
        var jumped = ratios.Count(ratio => ratio is > ManyTimes or < 1 / ManyTimes);
        if (ratios.Count > 0 && ratios[ratios.Count / 2] is var middle && middle is >= 1.1m or <= 0.9m)
        {
            yield return Moved(field.Name, middle);
        }
        else if (IsMany(jumped, ratios.Count))
        {
            yield return new CheckReason(CheckCode.PricesUneven, field.Name, RunCompare.Of(jumped), RunCompare.Of(ratios.Count));
        }
        else if (same.Share < 0.5 && RunCompare.LevelOf(run, field.Id)?.Price / RunCompare.LevelOf(last, field.Id)?.Price is { } level and (> 1.25 or < 0.8))
        {
            yield return Average(field.Name, (decimal)level, run.Good * (1 - same.Share), last.Articles.IsWhole);
        }
    }

    /// <summary>One article in a hundred is too many, and one in a short list too. One or two among many may have been corrected.</summary>
    private static bool IsMany(int some, int all) => some > 0 && (some * 20 >= all || (some > Few && some * 100 >= all));

    /// <summary>Another currency, or a price for a hundred pieces.</summary>
    private static CheckReason? Unit(TargetField field, IReadOnlyList<PricePair> pairs)
    {
        var other = pairs.Where(pair => !PriceUnit.Fits(pair.UnitBefore, pair.UnitNow)).ToList();
        if (IsMany(other.Count, pairs.Count))
        {
            var (before, now) = other.CountBy(pair => (pair.UnitBefore, pair.UnitNow)).MaxBy(one => one.Value).Key;
            return before.Length > 0 && now.Length > 0 ? new CheckReason(CheckCode.UnitChanged, field.Name, RunCompare.Of(other.Count), RunCompare.Of(pairs.Count), before, now) : NewOrGone(before, now);
        }

        return pairs.Count > 0 && (Usual(pair => pair.UnitBefore), Usual(pair => pair.UnitNow)) is var (was, unit) && was != unit ? NewOrGone(was, unit) : null;

        CheckReason NewOrGone(string before, string now) => before.Length == 0 ? new(CheckCode.UnitNew, field.Name, now) : new(CheckCode.UnitGone, field.Name, before);

        string Usual(Func<PricePair, string> of) => pairs.CountBy(of).MaxBy(one => one.Value).Key;
    }

    private static CheckReason Moved(string field, decimal ratio) => ratio >= ManyTimes ? new(CheckCode.PriceTimes, field, RunCompare.Of((long)Math.Round(ratio)))
        : ratio > 1 ? new(CheckCode.PriceHigher, field, Percent(ratio))
        : new(CheckCode.PriceLower, field, Percent(ratio));

    /// <summary>Most articles are new, and their prices can only be looked at together.</summary>
    private static CheckReason Average(string field, decimal ratio, double others, bool isCounted)
    {
        var step = isCounted ? 1 : Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(Math.Max(1, others))) - 1)); // of a long list only a part was compared
        return new(ratio > 1 ? CheckCode.AverageHigher : CheckCode.AverageLower, field, Percent(ratio), RunCompare.Of((long)(Math.Round(others / step) * step)));
    }

    private static string Percent(decimal ratio) => RunCompare.Of((long)Math.Round(Math.Abs(ratio - 1) * 100));
}
