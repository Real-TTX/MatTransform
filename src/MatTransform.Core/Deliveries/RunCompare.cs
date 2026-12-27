using System.Globalization;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>
/// Compares a list with the last one of the supplier that has gone out. Whatever looks like another supplier, a part of a list or wrong prices is a reason to wait: a click too many costs a moment,
/// a wrong list in the shop costs money.
/// </summary>
public static class RunCompare
{
    private const int MostFindings = 5;

    /// <summary>From here on a price is named by how many times it is the old one.</summary>
    private const decimal ManyTimes = 3;

    /// <param name="last">The last run of the profile that has gone out, with another delivery.</param>
    /// <param name="run">The one that was calculated just now.</param>
    /// <param name="basis">What the profile does by itself, see <see cref="DeliveryRun.Basis"/>.</param>
    internal static IReadOnlyList<CheckReason> With(DeliveryRun last, DeliveryRun run, SameArticles same, string basis, string supplier)
    {
        var reasons = new List<CheckReason>();
        if (same.Known > 0 && same.Found * 5 < same.Known)
        {
            reasons.Add(new CheckReason(CheckCode.OtherArticles, Of(same.Found), Of(same.Known), supplier));
        }
        else if (same.Names() is { Other: > 0 } names && names.Other * 2 >= names.Compared)
        {
            reasons.Add(new CheckReason(CheckCode.OtherNames, Of(names.Other), Of(names.Compared), supplier));
        }

        if (basis != last.Basis && basis != last.Seen)
        {
            reasons.Add(new CheckReason(CheckCode.ChangedSince));
        }

        if (run.Good * 3L < last.Good * 2L)
        {
            reasons.Add(new CheckReason(CheckCode.FewerRows, Of(run.Good), Of(last.Good)));
        }
        else if (run.Good > (last.Good * 3L) + 10)
        {
            reasons.Add(new CheckReason(CheckCode.MoreRows, Of(run.Good), Of(last.Good)));
        }

        if (run.HeldBack > Tolerated(last.HeldBack) || (run.HeldBack > last.HeldBack * 2L && run.HeldBack * 10L > run.Read))
        {
            reasons.Add(new CheckReason(CheckCode.MoreHeldBack, Of(run.HeldBack), Of(last.HeldBack)));
        }

        reasons.AddRange(run.Input.Fields.Where(field => run.Input.Carries(field.Id)).SelectMany(field => Field(last, run, same, field)));
        reasons.AddRange(Findings(last, run).Take(MostFindings));
        return reasons;
    }

    /// <summary>Twice as many of a small number are no news.</summary>
    internal static long Tolerated(int before) => (before * 2L) + 10;

    /// <summary>What has become of the values of one field.</summary>
    private static IEnumerable<CheckReason> Field(DeliveryRun last, DeliveryRun run, SameArticles same, TargetField field)
    {
        if (last.Levels.FirstOrDefault(level => level.Field == field.Id) is not { Filled: > 0 } before || run.Levels.FirstOrDefault(level => level.Field == field.Id) is not { } now)
        {
            yield break; // it was empty, and nobody misses it
        }

        var (missing, was) = (run.Good - now.Filled, last.Good - before.Filled);
        var (share, usual) = (Share(missing, run.Good), Share(was, last.Good));
        if (missing > was && share > (usual * 1.2m) + (field.Type == FieldType.Money ? 0 : 0.1m))
        {
            yield return new CheckReason(CheckCode.FieldMissing, field.Name, Of(missing), Of(was));
        }

        if (field.Type != FieldType.Money)
        {
            yield break;
        }

        var ratios = same.Ratios(field.Id);
        var jumped = ratios.Count(ratio => ratio is > ManyTimes or < 1 / ManyTimes);
        if (ratios.Count > 0 && ratios[ratios.Count / 2] is var middle && middle is >= 1.1m or <= 0.9m)
        {
            yield return Moved(field.Name, middle);
        }
        else if (jumped * 10 >= ratios.Count && jumped > 0)
        {
            yield return new CheckReason(CheckCode.PricesUneven, field.Name, Of(jumped), Of(ratios.Count));
        }
        else if (now.Price / before.Price is { } level and (> 1.25 or < 0.8)) // the first articles are the same, but something further down is not
        {
            yield return Moved(field.Name, (decimal)level);
        }
    }

    private static CheckReason Moved(string field, decimal ratio) => ratio >= ManyTimes ? new(CheckCode.PriceTimes, field, Of((long)Math.Round(ratio)))
        : ratio > 1 ? new(CheckCode.PriceHigher, field, Of((long)Math.Round((ratio - 1) * 100)))
        : new(CheckCode.PriceLower, field, Of((long)Math.Round((1 - ratio) * 100)));

    /// <summary>Kinds of errors and hints that are new, or stand in far more rows. A field without a value is not among them: that is counted for every field.</summary>
    private static IEnumerable<CheckReason> Findings(DeliveryRun last, DeliveryRun run)
    {
        var known = last.Findings.GroupBy(finding => Kind(last.Input, finding)).ToDictionary(group => group.Key, group => group.Sum(finding => finding.Rows), StringComparer.Ordinal);
        foreach (var finding in run.Findings.Where(finding => !finding.IsWithoutPrice))
        {
            if (!known.TryGetValue(Kind(run.Input, finding), out var before))
            {
                yield return finding.Rule is null ? new CheckReason(CheckCode.NewFinding, [NameOf(run.Input, finding), Of(finding.Rows), .. Problem(finding)]) : new CheckReason(CheckCode.NewReport, Of(finding.Rows));
            }
            else if (finding.Rows > Tolerated(before))
            {
                yield return finding.Rule is null ? new CheckReason(CheckCode.MoreFound, [NameOf(run.Input, finding), Of(finding.Rows), Of(before), .. Problem(finding)]) : new CheckReason(CheckCode.MoreReports, Of(finding.Rows), Of(before));
            }
        }
    }

    /// <summary>The same for the same trouble. A rule goes by what it does: its place changes when somebody puts another one in front.</summary>
    private static string Kind(RunInput input, CountedFinding finding)
    {
        var rule = finding.By() is { } place && input.RuleAt(place) is { } there ? input.Meant(there) : null;
        return EngineJson.Write(new { finding.Stage, finding.Field, finding.Code, Rule = rule is null ? null : rule with { Off = false, Title = null } });
    }

    private static string NameOf(RunInput input, CountedFinding finding) => input.Fields.FirstOrDefault(field => field.Id == finding.Field)?.Name ?? "";

    private static string[] Problem(CountedFinding finding) => [finding.Code.ToString(), finding.Values.Count > 0 ? finding.Values[0].Text : "", finding.Limit?.ToString(CultureInfo.InvariantCulture) ?? ""];

    private static decimal Share(int part, int all) => all == 0 ? 0 : (decimal)part / all;

    private static string Of(long number) => number.ToString(CultureInfo.InvariantCulture);
}
