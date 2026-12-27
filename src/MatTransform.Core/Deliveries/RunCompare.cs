using System.Globalization;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Deliveries;

/// <summary>
/// Compares a list with the last one of the supplier that has gone out. Whatever looks like another supplier, a part of a list or wrong prices is a reason to wait: a click too many costs a moment,
/// a wrong list in the shop costs money. What a person has let go is the measure for the next one.
/// </summary>
public static class RunCompare
{
    private const int MostFindings = 5;
    private const int MostFields = 3;

    /// <summary>One or two articles may always be an exception.</summary>
    private const int Few = 2;

    /// <param name="last">The last run of the profile that has gone out, with another delivery.</param>
    /// <param name="run">The one that was calculated just now. It hears how much each field has changed.</param>
    /// <param name="basis">What the profile does by itself, see <see cref="DeliveryRun.Basis"/>.</param>
    internal static IReadOnlyList<CheckReason> With(DeliveryRun last, DeliveryRun run, SameArticles same, string basis, string supplier)
    {
        run.Levels = [.. run.Levels.Select(level => level with { Changed = Share(same.Changes(level.Field)) ?? LevelOf(last, level.Field)?.Changed })];
        var reasons = new List<CheckReason>();
        var fields = run.Input.Fields.Where(field => run.Input.Carries(field.Id)).ToList();
        var renumbered = same.Renumbered;
        var isOther = same.Known > 0 && same.Found * 2 < same.Known;
        var isRenumbered = renumbered > 0 && (same.Found + renumbered) * 2 >= same.Known && (isOther || (renumbered > Few && renumbered * 10 >= same.Known));
        if (same.Known == 0)
        {
            reasons.Add(new CheckReason(CheckCode.NothingToTell));
        }
        else if (isRenumbered)
        {
            reasons.Add(new CheckReason(CheckCode.NewNumbers, Of(renumbered), Of(same.Known)));
        }
        else if (isOther)
        {
            reasons.Add(new CheckReason(CheckCode.OtherArticles, Of(same.Found), Of(same.Known), supplier));
        }

        if (same.Found > 0)
        {
            reasons.AddRange(fields.Where(field => field.Type == FieldType.Money).SelectMany(field => PriceCompare.Of(last, run, same, field)));
            reasons.AddRange(isOther ? [] : Values(last, run, same, fields, supplier));
        }

        reasons.AddRange(fields.Select(field => Missing(last, run, field)).OfType<CheckReason>());
        reasons.AddRange(Rows(last, run));
        reasons.AddRange(Findings(last, run).Take(MostFindings));
        if (basis != last.Basis && basis != last.Input.Basis())
        {
            reasons.Add(new CheckReason(CheckCode.ChangedSince));
        }

        return WithoutRepetition(last, run, reasons);
    }

    /// <summary>Twice as many of a small number are no news.</summary>
    internal static long Tolerated(int before) => (before * 2L) + 10;

    internal static FieldLevel? LevelOf(DeliveryRun run, string field) => run.Levels.FirstOrDefault(level => level.Field == field);

    internal static string Of(long number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The profile still fills the field the same way. When it does not, other names come from the profile, and nobody has to ask whether it is the right supplier.</summary>
    private static bool IsFilledAlike(DeliveryRun last, DeliveryRun run, string field) => MappingOf(last, field) == MappingOf(run, field);

    private static string MappingOf(DeliveryRun run, string field) => EngineJson.HashOf(run.Input.Profile.Fields.Where(mapping => mapping.FieldId == field));

    /// <summary>
    /// What has become of everything that is no price. A column that is mixed up with another one changes in every article. A stock does too, and somebody has let it go: from then on that is what
    /// the field is like.
    /// </summary>
    private static IEnumerable<CheckReason> Values(DeliveryRun last, DeliveryRun run, SameArticles same, IReadOnlyList<TargetField> fields, string supplier)
    {
        var changed = fields.Where(field => field.Type != FieldType.Money).Select(field => (Field: field, Now: same.Changes(field.Id)))
            .Where(one => one.Now.Changed > Few && one.Now.Changed * 2 >= one.Now.Compared && !(LevelOf(last, one.Field.Id)?.Changed * 2 >= Share(one.Now))).ToList();
        if (same.Names() is { Other: > 0 } names && names.Other * 2 >= names.Compared && last.Articles.Telling.Any(id => changed.Exists(one => one.Field.Id == id) && IsFilledAlike(last, run, id)))
        {
            yield return new CheckReason(CheckCode.OtherNames, Of(names.Other), Of(names.Compared), supplier);
            changed.RemoveAll(one => last.Articles.Telling.Contains(one.Field.Id));
        }

        foreach (var (field, now) in changed.Take(MostFields))
        {
            yield return new CheckReason(CheckCode.ValuesChanged, field.Name, Of(now.Changed), Of(now.Compared));
        }

        if (changed.Count > MostFields)
        {
            yield return new CheckReason(CheckCode.MoreFields, Of(changed.Count - MostFields));
        }
    }

    /// <summary>A field that is empty in more articles than last time.</summary>
    private static CheckReason? Missing(DeliveryRun last, DeliveryRun run, TargetField field)
    {
        if (LevelOf(last, field.Id) is not { Filled: > 0 } before || LevelOf(run, field.Id) is not { } now)
        {
            return null; // it was empty, and nobody misses it
        }

        var (missing, was) = (run.Good - now.Filled, last.Good - before.Filled);
        var (share, usual) = (Share(missing, run.Good), Share(was, last.Good));
        var isMore = field.Type != FieldType.Money ? share > (usual * 1.2m) + 0.1m
            : was == 0 || missing > Tolerated(was) || share > usual + 0.1m; // where every article had its price, one without is news
        return missing > was && isMore ? new CheckReason(CheckCode.FieldMissing, field.Name, Of(missing), Of(was)) : null;
    }

    /// <summary>What the number of rows says.</summary>
    private static IEnumerable<CheckReason> Rows(DeliveryRun last, DeliveryRun run)
    {
        var (repeated, before) = (run.Articles.Repeated, last.Articles.Repeated);
        if (repeated > Few && Share(repeated, run.Articles.Articles) > (Share(before, last.Articles.Articles) * 1.2m) + 0.05m)
        {
            yield return new CheckReason(CheckCode.Repeated, Of(repeated), Of(run.Articles.Articles), Of(before));
        }

        if (run.Good * 5L < last.Good * 4L)
        {
            yield return new CheckReason(CheckCode.FewerRows, Of(run.Good), Of(last.Good));
        }
        else if (run.Good > (last.Good * 3L) + 10)
        {
            yield return new CheckReason(CheckCode.MoreRows, Of(run.Good), Of(last.Good));
        }

        if (run.HeldBack > Tolerated(last.HeldBack) || (run.HeldBack > last.HeldBack * 2L && run.HeldBack * 10L > run.Read))
        {
            yield return new CheckReason(CheckCode.MoreHeldBack, Of(run.HeldBack), Of(last.HeldBack));
        }
    }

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

    /// <summary>When the errors are named already, nobody needs to hear that the rows with them stay out and are missing in the list.</summary>
    private static List<CheckReason> WithoutRepetition(DeliveryRun last, DeliveryRun run, List<CheckReason> reasons)
    {
        var more = run.HeldBack - last.HeldBack;
        var named = run.Findings.Where(finding => finding.Blocks && finding.Rule is null).Select(finding => finding.Rows).DefaultIfEmpty().Max();
        if (more > 0 && named >= more && reasons.Exists(reason => reason.Code is CheckCode.NewFinding or CheckCode.MoreFound))
        {
            reasons.RemoveAll(reason => reason.Code == CheckCode.MoreHeldBack || (reason.Code == CheckCode.FewerRows && (run.Good + (long)more) * 5 >= last.Good * 4L));
        }

        return reasons;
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

    private static double? Share((int Changed, int Compared) one) => one.Compared == 0 ? null : (double)one.Changed / one.Compared;
}
