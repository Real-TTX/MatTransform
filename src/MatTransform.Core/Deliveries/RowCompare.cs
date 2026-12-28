using System.Globalization;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>What has become of the number of rows, and of those that are wrong.</summary>
internal static class RowCompare
{
    public static IReadOnlyList<CheckReason> Of(DeliveryRun last, DeliveryRun run)
    {
        var (rows, findings) = (Rows(last, run).ToList(), Findings(last, run).ToList());
        var more = run.HeldBack - last.HeldBack;
        var named = run.Findings.Where(finding => finding.Blocks && finding.Rule is null).Select(finding => finding.Rows).DefaultIfEmpty().Max();
        if (more > 0 && named >= more && findings.Exists(reason => reason.Code is CheckCode.NewFinding or CheckCode.MoreFound)) // the error is named, so nobody has to hear that its rows stay out and are missing
        {
            rows.RemoveAll(reason => reason.Code == CheckCode.MoreHeldBack || (reason.Code == CheckCode.FewerRows && (run.Good + (long)more) * 5 >= last.Good * 4L));
        }

        return [.. rows, .. findings];
    }

    private static IEnumerable<CheckReason> Rows(DeliveryRun last, DeliveryRun run)
    {
        var (repeated, before) = (run.Articles.Repeated, last.Articles.Repeated);
        if (repeated > RunCompare.Few && Share(repeated, run.Articles.Articles) > (Share(before, last.Articles.Articles) * 1.2m) + 0.05m)
        {
            yield return new CheckReason(CheckCode.Repeated, RunCompare.Of(repeated), RunCompare.Of(run.Articles.Articles), RunCompare.Of(before));
        }

        if (run.Good * 5L < last.Good * 4L)
        {
            yield return new CheckReason(CheckCode.FewerRows, RunCompare.Of(run.Good), RunCompare.Of(last.Good));
        }
        else if (run.Good > (last.Good * 3L) + 10)
        {
            yield return new CheckReason(CheckCode.MoreRows, RunCompare.Of(run.Good), RunCompare.Of(last.Good));
        }

        if (run.HeldBack > RunCompare.Tolerated(last.HeldBack) || (run.HeldBack > last.HeldBack * 2L && run.HeldBack * 10L > run.Read))
        {
            yield return new CheckReason(CheckCode.MoreHeldBack, RunCompare.Of(run.HeldBack), RunCompare.Of(last.HeldBack));
        }
    }

    /// <summary>
    /// Kinds of errors and hints that are new, or stand in far more rows. A field without a value is not among them: that is counted for every field. Neither is what does no harm.
    /// </summary>
    private static IEnumerable<CheckReason> Findings(DeliveryRun last, DeliveryRun run)
    {
        var known = last.Findings.GroupBy(finding => Kind(last.Input, finding)).ToDictionary(group => group.Key, group => group.Sum(finding => finding.Rows), StringComparer.Ordinal);
        foreach (var finding in run.Findings.Where(finding => finding is { IsWithoutPrice: false, IsHarmless: false }))
        {
            if (!known.TryGetValue(Kind(run.Input, finding), out var before))
            {
                yield return finding.Rule is null ? new CheckReason(CheckCode.NewFinding, [NameOf(run.Input, finding), RunCompare.Of(finding.Rows), .. Problem(finding)]) : new CheckReason(CheckCode.NewReport, RunCompare.Of(finding.Rows));
            }
            else if (finding.Rows > RunCompare.Tolerated(before))
            {
                yield return finding.Rule is null ? new CheckReason(CheckCode.MoreFound, [NameOf(run.Input, finding), RunCompare.Of(finding.Rows), RunCompare.Of(before), .. Problem(finding)]) : new CheckReason(CheckCode.MoreReports, RunCompare.Of(finding.Rows), RunCompare.Of(before));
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
}
