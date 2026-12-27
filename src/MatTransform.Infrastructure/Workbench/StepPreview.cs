using MatTransform.Core.Bench;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>What one step makes of values from the file, while somebody is still filling in its form.</summary>
internal static class StepPreview
{
    private const int Most = 4;

    /// <param name="source">Made with the same profile. Its numbers may be those of the last one: they say which rows are worth a look.</param>
    /// <param name="at">The place of the step.</param>
    /// <param name="first">The row that is looked at first.</param>
    public static IReadOnlyList<TriedValue> Run(BenchSource source, string field, int at, int? first)
    {
        var profile = source.Input.Profile;
        var fields = field == ProfileEdit.All ? Reached(source) : [field];
        var step = field == ProfileEdit.All ? profile.SharedSteps[at].Step : ProfileEdit.StepsOf(source.Draft.Content, field)[at];
        var run = source.Look(source.Input.On);
        var wrong = fields.SelectMany(id => source.Known.Of(id)).SelectMany(finding => finding.FirstRows);
        return
        [
            .. source.Run(run, first is { } row ? wrong.Append(row) : wrong).Values
                .SelectMany(result => fields.Select(id => (IsFirst: result.Number == first, Tried: Of(run.Trace(result, id), step))))
                .Where(one => one.Tried is not null)
                .OrderByDescending(one => one.IsFirst).ThenBy(one => one.Tried!.Before == one.Tried.After) // what changes says more than what stays
                .Select(one => one.Tried!).DistinctBy(one => one.Before).Take(Most),
        ];
    }

    private static TriedValue? Of(ValueTrace trace, Step step)
    {
        var before = new Outcome(trace.Start);
        foreach (var traced in trace.Steps)
        {
            if (ReferenceEquals(traced.Step, step))
            {
                return new TriedValue(before, traced.After);
            }

            before = traced.After;
        }

        return null;
    }

    private static IReadOnlyList<string> Reached(BenchSource source) =>
        [.. source.Input.Fields.Where(field => source.ColumnOf(field.Id) is not null && (source.Input.Profile.SharedForAllFields || field.Type is FieldType.Text or FieldType.Gtin)).Select(field => field.Id)];
}
