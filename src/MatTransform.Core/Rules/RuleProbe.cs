using System.Text.Json;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Rules;

/// <summary>What a rule makes of one value.</summary>
/// <param name="Before">The value as it was typed.</param>
/// <param name="Steps">What stands there behind each step of the rule. Nothing behind one that is switched off or only hands on an error.</param>
/// <param name="After">What comes out.</param>
public sealed record ProbedValue(string Before, IReadOnlyList<Outcome?> Steps, Outcome After);

/// <summary>What a step makes of a value on its way.</summary>
/// <param name="Type">The type of the field it goes into, or for a rule the one it is made for.</param>
public sealed record TriedValue(Outcome Before, Outcome After, FieldType Type);

/// <summary>Runs typed values through the engine, the same way as a file.</summary>
public static class RuleProbe
{
    private const string Column = "value";
    private const string Field = "value";
    private const int MostTried = 4;

    /// <summary>So much of a text is kept. Behind each of 300 steps stands one, for each of 100 lines.</summary>
    private const int LongestShown = 1_000;

    /// <summary>The lines of a text area, without the empty ones at the end.</summary>
    public static IReadOnlyList<string> Lines(string? typed)
    {
        var lines = CleanText.Of(typed ?? "").Split('\n').Take(Limits.TestLines).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    public static IReadOnlyList<ProbedValue> Run(IReadOnlyList<Step> steps, RuleStage stage, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            return [];
        }

        // the engine skips a row without any value, so each has its number beside it
        using var file = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(values.Select((value, line) => new { value, line })));
        using var table = SourceTable.Open(file, "values.json", new ReadOptions { Kind = FileKind.Json });
        var profile = stage == RuleStage.Shared
            ? new Profile { SharedSteps = [.. steps.Select((step, place) => new SharedStep(place.ToString(), step))], Fields = [new FieldMapping(Field, Column)] }
            : new Profile { Fields = [new FieldMapping(Field, Column) { Steps = steps }] };
        var run = new Transformation(table, [new TargetField(Field, Field, Field, TypeFor(steps))], profile with { Numbers = NumberStyle.German });
        return [.. run.Rows().Zip(values, (row, value) => Read(steps, run.Trace(row, Field), value))];
    }

    /// <summary>What one step makes of the values as they reach it: each of them once.</summary>
    /// <param name="place">Where the step stands in the list.</param>
    public static IReadOnlyList<TriedValue> Try(IReadOnlyList<Step> steps, int place, RuleStage stage, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var (before, after) = (steps.Take(place).ToList(), steps.Take(place).Append(steps[place] with { Off = false }).ToList());
        return [.. Run(before, stage, values).Zip(Run(after, stage, values), (one, two) => new TriedValue(one.After, two.After, TypeFor(after))).DistinctBy(tried => tried.Before).Take(MostTried)];
    }

    /// <summary>Whoever reads a number has a field for numbers in mind, and there the engine watches the sign in front of the cents.</summary>
    private static FieldType TypeFor(IEnumerable<Step> steps) => steps.Any(step => step is { Off: false } and (ReadNumber or FirstNumber or NumberStep)) ? FieldType.Number : FieldType.Text;

    private static ProbedValue Read(IReadOnlyList<Step> steps, ValueTrace trace, string value)
    {
        var done = new Queue<TracedStep>(trace.Steps);
        var after = new List<Outcome?>();
        var last = Short(trace.Start);
        foreach (var step in steps)
        {
            var next = step.Off || done.Count == 0 ? (Outcome?)null : Short(done.Dequeue().After);
            after.Add(next is { Problem: { } problem } && problem == last.Problem ? null : next);
            last = next ?? last;
        }

        return new ProbedValue(value, after, last);
    }

    private static Outcome Short(Outcome outcome) => outcome switch
    {
        { Problem: { Found.Length: > LongestShown } problem } => problem with { Found = CleanText.Cut(problem.Found, LongestShown) },
        { Problem: null, Value: { Kind: ValueKind.Text } value } when value.AsText().Length > LongestShown => Value.Of(CleanText.Cut(value.AsText(), LongestShown)),
        _ => outcome,
    };
}
