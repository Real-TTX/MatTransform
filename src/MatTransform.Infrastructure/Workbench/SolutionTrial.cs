using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>
/// Tries what may solve a finding with the rows that are here without reading the file: the first ones, those of the finding, those of every spelling in the column, and one more for every
/// value that was found, because that stands maybe only far below. What fails here is not offered.
/// </summary>
internal sealed class SolutionTrial
{
    private readonly BenchSource _source;
    private readonly string _field;
    private readonly CountedFinding _finding;
    private readonly int _place;
    private readonly IReadOnlyList<SourceRow> _rows;
    private readonly Dictionary<int, ResultRow> _before;

    /// <summary>A row with the value that the finding is shown with, else any with the finding; nothing when none is here.</summary>
    private readonly int? _example;

    public SolutionTrial(BenchSource source, string field, CountedFinding finding)
    {
        (_source, _field, _finding) = (source, field, finding);
        _place = source.Input.Fields.Index().First(one => one.Item.Id == field).Index;
        var name = source.ColumnOf(field);
        var tally = name is null ? null : source.Known.Columns.GetValueOrDefault(name);
        var rows = source.With(finding.FirstRows.Concat((tally?.Shapes ?? []).Concat(tally?.Values ?? []).SelectMany(spelling => spelling.FirstRows)));
        var first = finding.FirstRows.Select(source.Find).OfType<SourceRow>().FirstOrDefault();
        var column = name is null ? -1 : source.Look(table => table.IndexOf(name));
        IReadOnlyList<SourceRow> made = first is null || column < 0 ? [] : [.. finding.Values.Select((value, at) => With(first, rows[^1].Number + 1 + at, column, Value.Of(value.Text)))];
        _before = Run(source.Input, [.. rows, .. made]);
        var check = Check(leavesOut: false);
        _rows = [.. rows, .. made.Where(row => _before.TryGetValue(row.Number, out var result) && check.Has(result))]; // a value that was found behind a step says nothing as a cell
        var found = _rows.Where(row => _before.TryGetValue(row.Number, out var result) && check.Has(result)).ToList();
        _example = (found.Find(row => column >= 0 && finding.Values is [var shown, ..] && row.Cells[column].AsText() == shown.Text) ?? found.FirstOrDefault())?.Number;
    }

    /// <returns>The same, now known to help; nothing when it does not.</returns>
    public Advice? Try(Advice advice)
    {
        var after = Run(With(_source.Input, _source.Draft.Content, advice, _field), _rows);
        var check = Check(advice.Rule is not null);
        foreach (var row in _rows)
        {
            check.Add(_before.GetValueOrDefault(row.Number), after.GetValueOrDefault(row.Number));
        }

        // several steps for words and numbers together have no single answer
        var isQuestion = advice.More.Count == 0 && (advice.Step is FirstNumber || _finding.Code is ProblemCode.NumberUnsure or ProblemCode.DateUnsure);
        return check.Result.Fault is not null || _example is not { } example ? null : advice with { Solves = true, Meaning = isQuestion && after.TryGetValue(example, out var shown) ? shown.Values[_place] : null };
    }

    /// <summary>What the file is calculated with when this was done.</summary>
    public static RunInput With(RunInput input, ProfileContent content, Advice advice, string field) => input with { Profile = advice.Apply(content with { Profile = input.Profile }, field, input.Meant).Profile };

    /// <summary>The own step of the field in which the finding comes up; nothing when the value itself or the target causes it.</summary>
    public Step? Cause() => _source.Look(table =>
    {
        var run = Single(_source.Input).On(table);
        return run.Rows(_rows).Where(row => FieldViews.Of(row, _field).Any(problem => problem.Code == _finding.Code)).Take(1)
            .Select(row => run.Trace(row, _field).Steps.FirstOrDefault(step => step.After.Problem?.Code == _finding.Code)).FirstOrDefault() is { Shared: false } found ? found.Step : null;
    });

    private SolutionCheck Check(bool leavesOut) => new(_source.Input.Fields, _finding, leavesOut);

    private Dictionary<int, ResultRow> Run(RunInput input, IReadOnlyList<SourceRow> rows) => _source.Look(Single(input).On).Rows(rows).ToDictionary(row => row.Number);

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
}
