using System.Diagnostics;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>The one pass over all rows that counts everything the workbench shows.</summary>
public static class Tallying
{
    private const int MostValues = 20;
    private const int LongestValue = 200;

    /// <param name="rows">All rows of the table, or some of them for a first look.</param>
    /// <param name="keep">Gets the rows that somebody may want to look at afterwards.</param>
    public static Tally Run(SourceTable table, RunInput input, IEnumerable<SourceRow> rows, Action<SourceRow>? keep = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(input);
        var watch = Stopwatch.StartNew();
        var (report, values) = (new RunReport(), new Dictionary<FindingKey, ValueCount>());
        var columns = new Dictionary<int, ColumnCount>();
        var fields = new Dictionary<string, ColumnCount>(StringComparer.Ordinal);
        foreach (var mapping in input.Profile.Fields)
        {
            if (mapping.Column is { } name && table.IndexOf(name) is var place and >= 0)
            {
                fields[mapping.FieldId] = columns.TryGetValue(place, out var known) ? known : columns[place] = new ColumnCount();
            }
        }

        var shared = input.Profile.SharedSteps.Any(step => !step.Step.Off) ? new SharedCount(table, input) : null;
        foreach (var row in input.On(table).Rows(rows, report))
        {
            var worth = false;
            foreach (var (place, count) in columns)
            {
                worth |= count.Add(row.Source.Cells[place], row.Number);
            }

            foreach (var problem in row.Problems)
            {
                worth |= Count(values, problem);
                if (problem is { Problem.Blocks: true, FieldId: { } field } && fields.TryGetValue(field, out var bad))
                {
                    bad.MarkBad(field);
                }
            }

            shared?.Add(row.Source);
            if (worth)
            {
                keep?.Invoke(row.Source);
            }
        }

        return new Tally(report.Read, report.Good, report.HeldBack, report.Dropped, [.. report.Findings.Select(finding => Counted(finding, values))],
            columns.ToDictionary(one => table.Columns[one.Key].Name, one => one.Value.Result(), StringComparer.OrdinalIgnoreCase), shared?.Result() ?? new Dictionary<string, SharedTally>()) { Took = watch.Elapsed };
    }

    /// <returns>Whether the row is one of the first with this problem.</returns>
    private static bool Count(Dictionary<FindingKey, ValueCount> values, RowProblem problem)
    {
        var key = new FindingKey(problem.Stage, problem.FieldId, problem.Rule, problem.Problem.Code, problem.Problem.Limit);
        if (!values.TryGetValue(key, out var count))
        {
            values.Add(key, count = new ValueCount());
        }

        return count.Add(problem.Problem.Found);
    }

    private static CountedFinding Counted(Finding finding, Dictionary<FindingKey, ValueCount> values)
    {
        var count = values[new FindingKey(finding.Stage, finding.FieldId, finding.Rule, finding.Code, finding.Limit)];
        return new CountedFinding(finding.Stage, finding.FieldId, finding.Code, finding.Limit, finding.Blocks, finding.Rows, count.Values, count.HasMore, finding.FirstRows);
    }

    private readonly record struct FindingKey(Stage Stage, string? Field, int? Rule, ProblemCode Code, decimal? Limit);

    private sealed class ValueCount
    {
        private const int RowsToKeep = 10;

        private readonly Dictionary<string, int> _values = new(StringComparer.Ordinal);
        private int _rows;

        public bool HasMore { get; private set; }

        public IReadOnlyList<(string Text, int Rows)> Values => [.. _values.Select(one => (one.Key, one.Value)).OrderByDescending(one => one.Value)];

        public bool Add(string? found)
        {
            if (found is not null)
            {
                var text = CleanText.Cut(found, LongestValue);
                if (_values.TryGetValue(text, out var rows))
                {
                    _values[text] = rows + 1;
                }
                else if (_values.Count < MostValues)
                {
                    _values.Add(text, 1);
                }
                else
                {
                    HasMore = true;
                }
            }

            return ++_rows <= RowsToKeep;
        }
    }

    /// <summary>Runs beside the rows and looks at what comes out of the shared steps alone.</summary>
    private sealed class SharedCount
    {
        private readonly Transformation _run;
        private readonly int[] _places;
        private readonly SharedTally?[] _found;
        private readonly SourceRow[] _next = new SourceRow[1];
        private readonly IEnumerator<ResultRow> _results;

        public SharedCount(SourceTable table, RunInput input)
        {
            _run = input.SharedOn(table);
            _places = [.. _run.Fields.Select(field => ProfileEdit.ColumnOf(input.Profile, field.Id) is { } column ? table.IndexOf(column) : -1)];
            _found = new SharedTally?[_places.Length];
            _results = _run.Rows(Feed()).GetEnumerator();
        }

        public void Add(SourceRow row)
        {
            _next[0] = row;
            _results.MoveNext();
            for (var i = 0; i < _places.Length; i++)
            {
                if (_places[i] < 0)
                {
                    continue;
                }

                var (before, after) = (row.Cells[_places[i]], _results.Current.Values[i]);
                if (before != after)
                {
                    _found[i] = _found[i] is { } first ? first with { Rows = first.Rows + 1 } : new SharedTally(1, before, after);
                }
            }
        }

        public IReadOnlyDictionary<string, SharedTally> Result() =>
            _run.Fields.Index().Where(field => _places[field.Index] >= 0).ToDictionary(field => field.Item.Id, field => _found[field.Index] ?? new SharedTally(0, Value.Empty, Value.Empty), StringComparer.Ordinal);

        /// <summary>The engine asks for the next row, and it is always the one that has just been put there.</summary>
        private IEnumerable<SourceRow> Feed()
        {
            while (true)
            {
                yield return _next[0];
            }
        }
    }
}
