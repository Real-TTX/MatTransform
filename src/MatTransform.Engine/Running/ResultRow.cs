using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Running;

/// <summary>A finished row.</summary>
/// <param name="Source">The row of the file after the rules for rows.</param>
/// <param name="Values">In the order of the target fields.</param>
/// <param name="Problems">Errors and hints.</param>
public sealed record ResultRow(SourceRow Source, IReadOnlyList<Value> Values, IReadOnlyList<RowProblem> Problems)
{
    /// <summary>The number of the row in the file.</summary>
    public int Number => Source.Number;

    /// <summary>There is an error in the row, so it does not go out.</summary>
    public bool HeldBack { get; } = Problems.Any(problem => problem.Problem.Blocks);
}

/// <param name="Step">The step as it stands in the profile.</param>
/// <param name="Shared">The step is one for many fields.</param>
/// <param name="After">The value after the step.</param>
public sealed record TracedStep(Step Step, bool Shared, Outcome After);

/// <summary>How a value came about, step by step.</summary>
/// <param name="Start">What stands in the cell.</param>
/// <param name="Result">What the field gets, with the first thing there is to say about it. The row has all of them.</param>
/// <param name="Final">What goes out. Another value than the result when a rule for the finished rows has sorted the tiers.</param>
public sealed record ValueTrace(Value Start, IReadOnlyList<TracedStep> Steps, Outcome Result, Value Final);
