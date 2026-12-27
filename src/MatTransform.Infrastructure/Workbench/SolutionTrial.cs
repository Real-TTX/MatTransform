using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>
/// Tries what may solve a finding with the first rows of the file, those of the finding, and one more for every value that was found: that value stands maybe only far below, in a row that
/// nobody has kept.
/// </summary>
internal sealed class SolutionTrial
{
    private readonly BenchSource _source;
    private readonly string _field;
    private readonly ProblemCode _code;
    private readonly int _place;
    private readonly IReadOnlyList<SourceRow> _rows;
    private readonly Dictionary<int, State> _before;

    public SolutionTrial(BenchSource source, string field, CountedFinding finding)
    {
        (_source, _field, _code) = (source, field, finding.Code);
        _place = source.Input.Fields.Index().First(one => one.Item.Id == field).Index;
        var rows = source.With(finding.FirstRows);
        var first = finding.FirstRows.Select(source.Find).OfType<SourceRow>().FirstOrDefault();
        var column = source.ColumnOf(field) is { } name ? source.Look(table => table.IndexOf(name)) : -1;
        _rows = first is null || column < 0 ? rows : [.. rows, .. finding.Values.Select((value, at) => With(first, rows[^1].Number + 1 + at, column, Value.Of(value.Text)))];
        _before = Run(source.Input);
        foreach (var made in _before.Where(row => row.Key > rows[^1].Number && !row.Value.Has(_code)).ToList())
        {
            _before.Remove(made.Key); // the value was found behind a step, and as a cell it says nothing
        }
    }

    /// <returns>The same, now known to help; nothing when it does not.</returns>
    public Advice? Try(Advice advice)
    {
        var after = Run(_source.Input with { Profile = advice.Apply(_source.Draft.Content with { Profile = _source.Input.Profile }, _field).Profile });
        var found = _before.Where(row => row.Value.Has(_code)).ToList();
        if (found.Count == 0 || !found.TrueForAll(IsSolved) || !_before.All(row => row.Value.Has(_code) || IsUntouched(row.Value, after.GetValueOrDefault(row.Key))))
        {
            return null;
        }

        return advice with { Solves = true, Meaning = _code is ProblemCode.NumberUnsure or ProblemCode.DateUnsure ? after[found[0].Key].Value : null };

        // gone with its row, or gone and nothing else is wrong now
        bool IsSolved(KeyValuePair<int, State> row) => !after.TryGetValue(row.Key, out var now) ? advice.Rule is not null : !now.Has(_code) && now.Errors.IsSubsetOf(row.Value.Errors);
    }

    /// <summary>The own step of the field in which the finding comes up; nothing when the value itself or the target causes it.</summary>
    public Step? Cause() => _source.Look(table =>
    {
        var run = Single(_source.Input).On(table);
        return run.Rows(_rows).Where(row => FieldViews.Of(row, _field).Any(problem => problem.Code == _code)).Take(1)
            .Select(row => run.Trace(row, _field).Steps.FirstOrDefault(step => step.After.Problem?.Code == _code)).FirstOrDefault() is { Shared: false } found ? found.Step : null;
    });

    /// <summary>A row without the finding stays, with the same value and without a new error.</summary>
    private static bool IsUntouched(State before, State? after) => after is not null && after.Errors.IsSubsetOf(before.Errors) && (after.Value == before.Value || before.IsWrong);

    private Dictionary<int, State> Run(RunInput input) => _source.Look(Single(input).On).Rows(_rows).ToDictionary(row => row.Number, row => new State(
        row.Values[_place],
        [.. FieldViews.Of(row, _field).Select(problem => problem.Code)],
        row.Problems.Where(problem => problem.Problem.Blocks).Select(problem => (problem.FieldId, problem.Rule, problem.Problem.Code)).ToHashSet()));

    /// <summary>Without the rules that compare rows with each other: the made up rows have a number that is there already.</summary>
    private static RunInput Single(RunInput input) => input with
    {
        Profile = input.Profile with { RowRules = [.. input.Profile.RowRules.Where(rule => input.Meant(rule) is not DropRepeated)], ResultRules = [.. input.Profile.ResultRules.Where(rule => input.Meant(rule) is not DropRepeated)] },
    };

    private static SourceRow With(SourceRow row, int number, int column, Value value)
    {
        var cells = row.Cells.ToArray();
        cells[column] = value;
        return row with { Number = number, Cells = cells };
    }

    /// <param name="Problems">Those of the field, errors and hints.</param>
    /// <param name="Errors">All that hold the row back.</param>
    private sealed record State(Value Value, IReadOnlyList<ProblemCode> Problems, HashSet<(string? Field, int? Rule, ProblemCode Code)> Errors)
    {
        public bool IsWrong => Errors.Count > 0;

        public bool Has(ProblemCode code) => Problems.Contains(code);
    }
}
