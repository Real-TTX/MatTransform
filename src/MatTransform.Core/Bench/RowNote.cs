using MatTransform.Core.Deliveries;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>What somebody should know about a row that goes on.</summary>
/// <param name="Field">Nothing when it is about the row itself.</param>
/// <param name="Rule">The place of the rule that has found it.</param>
public sealed record RowNote(Stage Stage, Problem Problem, TargetField? Field = null, int? Rule = null);

/// <summary>Finds the notes of a row, the same ones that the hints at the end count.</summary>
public sealed class RowNotes
{
    private readonly RunInput _input;

    /// <summary>The places of the prices that every article should have.</summary>
    private readonly int[] _prices;

    public RowNotes(RunInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        _input = input;
        _prices = [.. input.ExpectedPrices().Select(price => input.Fields.Index().First(field => field.Item.Id == price).Index)];
    }

    /// <summary>What the rules for the rows of the file have reported.</summary>
    public static IEnumerable<RowNote> OfFile(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Problems.Where(problem => problem is { Stage: Stage.Rows, Rule: not null, Problem.Blocks: false }).Select(problem => new RowNote(problem.Stage, problem.Problem, null, problem.Rule));
    }

    /// <summary>Everything, the rules first, for a finished row. One with an error has none: the error counts.</summary>
    public IEnumerable<RowNote> OfResult(ResultRow row) => !Any(row) ? [] :
        row.Problems.OrderBy(problem => problem.Rule is null).Select(problem => new RowNote(problem.Stage, problem.Problem, _input.Fields.FirstOrDefault(field => field.Id == problem.FieldId), problem.Rule))
            .Concat(_prices.Where(at => row.Values[at].IsBlank).Select(at => new RowNote(Stage.Field, new Problem(ProblemCode.Missing), _input.Fields[at])));

    /// <summary>Whether a finished row has some. This is asked for every row of a file.</summary>
    public bool Any(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return !row.HeldBack && (row.Problems.Count > 0 || Array.Exists(_prices, at => row.Values[at].IsBlank));
    }
}
