using MatTransform.Core.Bench;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>What becomes of values from the file with a step, while somebody is still filling in its form. The value goes on to the end of the field: a step may look right, and yet the field does not take what it makes.</summary>
internal static class StepPreview
{
    private const int Most = 4;

    /// <param name="source">Made with the same profile. Its numbers may be those of the last one: they say which rows are worth a look.</param>
    /// <param name="at">The place of the step.</param>
    /// <param name="first">The row that is looked at first.</param>
    public static IReadOnlyList<TriedValue> Run(BenchSource source, string field, int at, int? first)
    {
        var profile = source.Input.Profile;
        var fields = source.Input.Fields.Where(field == ProfileEdit.All ? one => IsReached(source, one) : one => one.Id == field).ToList();
        var step = field == ProfileEdit.All ? profile.SharedSteps[at].Step : ProfileEdit.StepsOf(source.Draft.Content, field)[at];
        var run = source.Look(source.Input.On);
        var wrong = fields.SelectMany(one => source.FindingsOf(one.Id)).SelectMany(finding => finding.FirstRows);
        return
        [
            .. source.Run(run, first is { } row ? wrong.Append(row) : wrong).Values
                .SelectMany(result => fields.Select(one => (IsFirst: result.Number == first, Found: Of(run.Trace(result, one.Id), result, one, step))))
                .Where(one => one.Found.Tried is not null)
                .OrderByDescending(one => one.IsFirst).ThenByDescending(one => one.Found.Changes) // what the step changes says more than what it leaves alone
                .Select(one => one.Found.Tried!).DistinctBy(one => one.Before).Take(Most),
        ];
    }

    private static (TriedValue? Tried, bool Changes) Of(ValueTrace trace, ResultRow row, TargetField field, Step step)
    {
        var before = new Outcome(trace.Start);
        foreach (var traced in trace.Steps)
        {
            if (ReferenceEquals(traced.Step, step))
            {
                return (new TriedValue(before, FieldViews.EndOf(trace, row, field.Id), field.Type), traced.After != before);
            }

            before = traced.After;
        }

        return default;
    }

    private static bool IsReached(BenchSource source, TargetField field) => source.ColumnOf(field.Id) is not null && (source.Input.Profile.SharedForAllFields || field.Type is FieldType.Text or FieldType.Gtin);
}
