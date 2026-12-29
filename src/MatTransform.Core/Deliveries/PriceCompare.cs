using System.Globalization;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>What has become of the prices of one field. They are compared article by article: a list with other articles than last time has another average, and no price has changed.</summary>
internal static class PriceCompare
{
    /// <summary>From here on a price is named by how many times it is the old one.</summary>
    private const decimal ManyTimes = 3;

    /// <summary>So far hardly any price goes that nobody has mistyped: a clearance sale ends before. In a list that was compared as a whole a single one is enough.</summary>
    private const decimal Far = 8;

    /// <summary>The same in a long list, of which only a part was compared: three of a thousand stand for many.</summary>
    private const decimal VeryFar = 20;

    /// <summary>In a shorter list a fifth of the articles is a handful, and they may well have become dearer.</summary>
    private const int ManyArticles = 300;

    public static IEnumerable<CheckReason> Of(DeliveryRun last, DeliveryRun run, SameArticles same, TargetField field)
    {
        var pairs = same.Prices(field.Id);
        var reasons = new[] { Unit(field, pairs), Steps(field, pairs, last.Articles.IsWhole), Newcomers(run, same, field, pairs) }.OfType<CheckReason>().ToList();
        return reasons.Count > 0 ? reasons : Average(last, run, same, field) is { } average ? [average] : [];
    }

    /// <summary>Another currency, or a price for a hundred pieces.</summary>
    private static CheckReason? Unit(TargetField field, IReadOnlyList<PricePair> pairs)
    {
        var other = pairs.Where(pair => !PriceUnit.Fits(pair.UnitBefore, pair.UnitNow)).ToList();
        if (RunCompare.IsMany(other.Count, pairs.Count))
        {
            var (before, now) = other.CountBy(pair => (pair.UnitBefore, pair.UnitNow)).MaxBy(one => one.Value).Key;
            return before.Length > 0 && now.Length > 0 ? new CheckReason(CheckCode.UnitChanged, field.Name, RunCompare.Of(other.Count), RunCompare.Of(pairs.Count), before, now) { Example = other.Where(pair => (pair.UnitBefore, pair.UnitNow) == (before, now)).Select(pair => ArticleExample.Of(pair.Article, pair.Now)).First() } : NewOrGone(before, now);
        }

        return pairs.Count > 0 && (Usual(pair => pair.UnitBefore), Usual(pair => pair.UnitNow)) is var (was, unit) && was != unit ? NewOrGone(was, unit) : null;

        CheckReason NewOrGone(string before, string now) => before.Length == 0 ? new(CheckCode.UnitNew, field.Name, now) : new(CheckCode.UnitGone, field.Name, before);

        string Usual(Func<PricePair, string> of) => pairs.CountBy(of).MaxBy(one => one.Value).Key;
    }

    /// <summary>The prices of the articles that are in both lists: all of them have moved, or too many of them.</summary>
    private static CheckReason? Steps(TargetField field, IReadOnlyList<PricePair> pairs, bool isWhole)
    {
        if (pairs.Count == 0)
        {
            return null;
        }

        var middle = pairs.OrderBy(pair => pair.Ratio).ElementAt(pairs.Count / 2);
        if (middle.Ratio is >= 1.1m or <= 0.9m)
        {
            return Moved(field.Name, middle.Ratio) with { Example = ArticleExample.Of(middle) };
        }

        var (jumped, farthest) = (pairs.Count(pair => pair.Step > ManyTimes), pairs.MaxBy(pair => pair.Step)!);
        if (RunCompare.IsMany(jumped, pairs.Count) || (isWhole && farthest.Step >= Far) || pairs.Count(pair => pair.Step > VeryFar) > RunCompare.Few)
        {
            return new CheckReason(CheckCode.PricesUneven, field.Name, RunCompare.Of(jumped), RunCompare.Of(pairs.Count)) { Example = ArticleExample.Of(farthest) };
        }

        var apart = pairs.Count(pair => pair.Step > 1.25m);
        return Together(field, pairs) ?? (pairs.Count >= ManyArticles && apart * 5 >= pairs.Count ? new CheckReason(CheckCode.PricesApart, field.Name, RunCompare.Of(apart), RunCompare.Of(pairs.Count)) { Example = ArticleExample.Of(farthest) } : null);
    }

    private static CheckReason Moved(string field, decimal ratio) => ratio >= ManyTimes ? new(CheckCode.PriceTimes, field, RunCompare.Of((long)Math.Round(ratio)))
        : ratio > 1 ? new(CheckCode.PriceHigher, field, Percent(ratio))
        : new(CheckCode.PriceLower, field, Percent(ratio));

    /// <summary>One group of articles with another price: gross instead of net, or for two pieces. Each of them has moved by the same step, and hardly anybody makes a brand that much dearer at once.</summary>
    private static CheckReason? Together(TargetField field, IReadOnlyList<PricePair> pairs)
    {
        const decimal Nearly = 1.005m; // cents are rounded, and below two euros that shows
        var steps = pairs.Where(pair => pair is { Before: >= 2, Step: > 1.15m and <= ManyTimes }).OrderBy(pair => pair.Ratio).ToList();
        var (most, middle, first) = (0, 0, 0);
        for (var i = 0; i < steps.Count; i++)
        {
            while (steps[i].Ratio > steps[first].Ratio * Nearly)
            {
                first++;
            }

            (most, middle) = i - first + 1 > most ? (i - first + 1, (i + first) / 2) : (most, middle);
        }

        return most > RunCompare.Few && most * 10 >= pairs.Count
            ? new CheckReason(steps[middle].Ratio > 1 ? CheckCode.GroupHigher : CheckCode.GroupLower, field.Name, RunCompare.Of(most), RunCompare.Of(pairs.Count), Percent(steps[middle].Ratio)) { Example = ArticleExample.Of(steps[middle]) } : null;
    }

    /// <summary>New articles have nothing to be compared with but the others beside them.</summary>
    private static CheckReason? Newcomers(DeliveryRun run, SameArticles same, TargetField field, IReadOnlyList<PricePair> pairs)
    {
        const int Enough = 10;
        const decimal Tenfold = 10;
        if (pairs.Count == 0 || run.Articles.PlaceOf(field.Id) is not { } place)
        {
            return null;
        }

        var fresh = run.Articles.Rows.Where(row => same.IsNew(row[0]!)).Select(row => (Article: row[0]!, ArticleSample.PriceOf(row[place])?.Price)).Where(one => one.Price is not null).OrderBy(one => one.Price).ToList();
        if (fresh.Count < Enough || same.Share > 0.9)
        {
            return null;
        }

        var ((article, middle), known) = (fresh[fresh.Count / 2], pairs.Select(pair => pair.Now).Order().ElementAt(pairs.Count / 2));
        var typical = middle!.Value;
        return typical >= known * Tenfold || typical * Tenfold <= known ? new CheckReason(CheckCode.NewcomersApart, field.Name, typical.ToString(CultureInfo.InvariantCulture), known.ToString(CultureInfo.InvariantCulture)) { Example = ArticleExample.Of(article, typical) } : null;
    }

    /// <summary>Most articles are new, and their prices can only be looked at together.</summary>
    private static CheckReason? Average(DeliveryRun last, DeliveryRun run, SameArticles same, TargetField field)
    {
        const int Enough = 10;
        if (same.Share >= 0.5 || RunCompare.LevelOf(run, field.Id) is not { Price: { } now } level || RunCompare.LevelOf(last, field.Id)?.Price is not { } before || (level.Filled < Enough && level.Filled * 2 < run.Good))
        {
            return null;
        }

        var ratio = (decimal)(now / before);
        if (ratio is <= 1.25m and >= 0.8m)
        {
            return null;
        }

        var others = run.Good * (1 - same.Share);
        var step = last.Articles.IsWhole ? 1 : Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(Math.Max(1, others))) - 1)); // of a long list only a part was compared
        return new CheckReason(ratio > 1 ? CheckCode.AverageHigher : CheckCode.AverageLower, field.Name, Percent(ratio), RunCompare.Of((long)(Math.Round(others / step) * step)));
    }

    private static string Percent(decimal ratio) => RunCompare.Of((long)Math.Round(Math.Abs(ratio - 1) * 100));
}
