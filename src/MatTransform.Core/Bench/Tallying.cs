using System.Diagnostics;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>The one pass over all rows that counts everything the workbench shows.</summary>
public static class Tallying
{
    private const int FirstArticles = 8;

    /// <summary>So many rows of the file are looked at before anything is counted. Of these it is remembered whether they stay.</summary>
    public const int FirstLook = 200;

    /// <param name="rows">All rows of the table, or some of them for a first look.</param>
    /// <param name="keep">Gets the rows that somebody may want to look at afterwards: as the file has them, and as the rules for rows have left them.</param>
    public static Tally Run(SourceTable table, RunInput input, IEnumerable<SourceRow> rows, Action<SourceRow, SourceRow>? keep = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(input);
        var watch = Stopwatch.StartNew();
        var (report, values, good) = (new RunReport(), new FindingValues(), new GoodRows(input.Fields));
        var (original, left) = ((SourceRow?)null, new Dictionary<int, RulePlace>());
        var (notes, reported, noted) = (new RowNotes(input), 0, 0);
        var hits = new RuleHits(report)
        {
            OnLeftOut = (row, rule, isNew) =>
            {
                reported += rule.Stage == Stage.Result && RowNotes.OfFile(row).Any() ? 1 : 0;
                if (isNew || report.Read <= FirstLook)
                {
                    left[row.Number] = rule;
                    keep?.Invoke(original!, row.Source);
                }
            },
        };
        var columns = new Dictionary<int, ColumnCount>();
        var fields = new Dictionary<string, ColumnCount>(StringComparer.Ordinal);
        foreach (var mapping in input.Profile.Fields)
        {
            if (mapping.Column is { } name && table.IndexOf(name) is var place and >= 0)
            {
                fields[mapping.FieldId] = columns.TryGetValue(place, out var known) ? known : columns[place] = new ColumnCount();
            }
        }

        var first = new List<ResultRow>();
        var shared = input.Profile.SharedSteps.Any(step => !step.Step.Off) ? new SharedCount(table, input) : null;
        foreach (var row in input.On(table).Rows(Watched(), report))
        {
            var worth = hits.TakeNew();
            foreach (var (place, count) in columns)
            {
                worth |= count.Add(row.Source.Cells[place], row.Number);
            }

            foreach (var problem in row.Problems)
            {
                worth |= values.Add(problem, original!);
                if (problem is { Problem.Blocks: true, FieldId: { } field } && fields.TryGetValue(field, out var bad))
                {
                    bad.MarkBad(field);
                }
            }

            reported += row.Problems.Count > 0 && RowNotes.OfFile(row).Any() ? 1 : 0;
            noted += notes.Any(row) ? 1 : 0;
            if (!row.HeldBack)
            {
                worth |= good.Add(row);
                if (first.Count < FirstArticles)
                {
                    first.Add(row);
                }
            }

            shared?.Add(row.Source);
            if (worth)
            {
                keep?.Invoke(original!, row.Source);
            }
        }

        return new Tally(report.Read, report.Good, report.HeldBack, report.Dropped, [.. values.Of(report), .. good.WithoutPrice],
            columns.ToDictionary(one => table.Columns[one.Key].Name, one => one.Value.Result(), StringComparer.OrdinalIgnoreCase), shared?.Result() ?? new Dictionary<string, SharedTally>())
        {
            First = first,
            Rules = hits.Result(input.Profile),
            Left = left,
            Reported = reported,
            Noted = noted,
            Signs = good.Signs,
            Took = watch.Elapsed,
        };

        IEnumerable<SourceRow> Watched()
        {
            foreach (var row in rows)
            {
                original = row;
                yield return row;
            }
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
