using MatTransform.Core.Documents;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>Counts the values behind every problem while the rows go by: "38 rows" helps less than "38 rows with 'on request'".</summary>
internal sealed class FindingValues
{
    private const int MostValues = 20;
    private const int LongestValue = 200;

    private readonly Dictionary<Key, Count> _counts = [];

    /// <param name="original">The row as the file has it.</param>
    /// <returns>Whether the row is one of the first with this problem.</returns>
    public bool Add(RowProblem problem, SourceRow original)
    {
        var key = new Key(problem.Stage, problem.FieldId, problem.Rule, problem.Problem.Code, problem.Problem.Limit);
        if (!_counts.TryGetValue(key, out var count))
        {
            _counts.Add(key, count = new Count());
        }

        if (problem.Problem is { Code: ProblemCode.Missing, Blocks: true } && IsHeading(original))
        {
            count.Headings++;
        }

        return count.Add(problem.Problem.Found);
    }

    /// <summary>What the engine has found, with the values. A row that a rule leaves out never came by, and its problem has none.</summary>
    public IReadOnlyList<CountedFinding> Of(RunReport report) => [.. report.Findings.Select(finding =>
    {
        var count = _counts.GetValueOrDefault(new Key(finding.Stage, finding.FieldId, finding.Rule, finding.Code, finding.Limit));
        return new CountedFinding(finding.Stage, finding.Code, finding.Blocks, finding.Rows, count?.Values ?? [], count?.HasMore ?? false, finding.FirstRows, finding.FieldId, finding.Limit, finding.Rule, count?.Headings ?? 0);
    })];

    /// <summary>A heading fills one cell, or a few of many.</summary>
    private static bool IsHeading(SourceRow row) => row.Cells.Count(cell => !cell.IsBlank) is var filled && (filled < 2 || filled * 4 <= row.Cells.Count);

    private readonly record struct Key(Stage Stage, string? Field, int? Rule, ProblemCode Code, decimal? Limit);

    private sealed class Count
    {
        private const int RowsToKeep = 10;

        private readonly Dictionary<string, int> _values = new(StringComparer.Ordinal);
        private int _rows;

        public bool HasMore { get; private set; }

        public int Headings { get; set; }

        public IReadOnlyList<CountedValue> Values => [.. _values.Select(one => new CountedValue(one.Key, one.Value)).OrderByDescending(one => one.Rows)];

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
}
