using System.Globalization;
using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Deliveries;

/// <summary>
/// Compares a list with the last one of the supplier that has gone out. Whatever looks like another supplier, a part of a list or wrong prices is a reason to wait: a click too many costs a moment,
/// a wrong list in the shop costs money. What a person has let go is the measure for the next one.
/// </summary>
public static class RunCompare
{
    /// <summary>One or two articles may always be an exception.</summary>
    internal const int Few = 2;

    private const int MostFields = 3;

    /// <param name="last">The last run of the profile that has gone out, with another delivery.</param>
    /// <param name="run">The one that was calculated just now. It hears which fields are others every time.</param>
    /// <param name="basis">What the profile does by itself, see <see cref="DeliveryRun.Basis"/>.</param>
    /// <param name="today">Where the installation is.</param>
    internal static IReadOnlyList<CheckReason> With(DeliveryRun last, DeliveryRun run, SameArticles same, string basis, string supplier, DateOnly today)
    {
        var fields = run.Input.Fields.Where(field => run.Input.Carries(field.Id)).ToList();
        var values = new ValueCompare(last, run, same);
        var articles = Articles(same, supplier);
        var reasons = new List<CheckReason>(articles is null ? [] : [articles]);
        if (same.Found > 0)
        {
            reasons.AddRange(fields.Where(field => field.Type == FieldType.Money).SelectMany(field => PriceCompare.Of(last, run, same, field)));
            reasons.AddRange(same.Found * 2 < same.Known ? [] : values.Of(fields, supplier));
        }

        reasons.AddRange(fields.Select(values.Filled).OfType<CheckReason>());
        reasons.AddRange(Alone(last, run, today));
        reasons.AddRange(RowCompare.Of(last, run));
        if (basis != last.Basis && basis != last.Input.Basis())
        {
            reasons.Add(new CheckReason(CheckCode.ChangedSince));
        }

        run.Levels = values.Remembered();
        return Shortened(reasons);
    }

    /// <summary>What a list says about itself, also when there is no other one to compare it with.</summary>
    internal static IEnumerable<CheckReason> Alone(DeliveryRun? last, DeliveryRun run, DateOnly today) =>
        run.Input.Fields.Where(field => run.Input.Carries(field.Id)).Select(field => ValueCompare.Far(last, run, field, today)).OfType<CheckReason>();

    /// <summary>Twice as many of a small number are no news.</summary>
    internal static long Tolerated(int before) => (before * 2L) + 10;

    /// <summary>One article in a hundred is too many, and one in a short list too. One or two among many may have been corrected.</summary>
    internal static bool IsMany(int some, int all) => some > 0 && (some * 20 >= all || (some > Few && some * 100 >= all));

    internal static FieldLevel? LevelOf(DeliveryRun run, string field) => run.Levels.FirstOrDefault(level => level.Field == field);

    internal static string Of(long number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether these are the articles of the supplier at all.</summary>
    private static CheckReason? Articles(SameArticles same, string supplier)
    {
        if (same.Known == 0)
        {
            return new CheckReason(CheckCode.NothingToTell);
        }

        var isOther = same.Found * 2 < same.Known;
        var renumbered = same.Renumbered;
        if (renumbered > 0 && (same.Found + renumbered) * 2 >= same.Known && (isOther || (renumbered > Few && renumbered * 10 >= same.Known)))
        {
            return new CheckReason(CheckCode.NewNumbers, Of(renumbered), Of(same.Known));
        }

        return isOther ? new CheckReason(CheckCode.OtherArticles, Of(same.Found), Of(same.Known), supplier) : null;
    }

    /// <summary>When all prices are wrong, one of them says it. No more than three fields are named, and how many others there are.</summary>
    private static List<CheckReason> Shortened(List<CheckReason> reasons)
    {
        var (named, others, prices) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal), new HashSet<CheckCode>());
        var shown = new List<CheckReason>();
        foreach (var reason in reasons.OrderBy(reason => reason.Rank))
        {
            if (reason.Field is not { } field)
            {
                shown.Add(reason);
            }
            else if ((named.Count < MostFields || named.Contains(field)) && (!reason.IsPrice || prices.Add(reason.Code)))
            {
                named.Add(field);
                shown.Add(reason);
            }
            else
            {
                others.Add(field);
            }
        }

        others.ExceptWith(named);
        if (others.Count > 0)
        {
            shown.Add(new CheckReason(CheckCode.MoreFields, Of(others.Count)));
        }

        return shown;
    }
}
