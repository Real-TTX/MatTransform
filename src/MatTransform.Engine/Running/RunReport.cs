using MatTransform.Engine.Values;

namespace MatTransform.Engine.Running;

/// <summary>Where a problem came up.</summary>
public enum Stage
{
    /// <summary>In a rule for the rows of the file.</summary>
    Rows,
    Field,

    /// <summary>In a rule for the finished rows.</summary>
    Result,
}

/// <param name="FieldId">The field, for <see cref="Stage.Field"/>.</param>
/// <param name="Rule">The place of the rule in its list, for the other two. Null when the row itself is wrong.</param>
public sealed record RowProblem(Stage Stage, string? FieldId, int? Rule, Problem Problem);

/// <summary>The place of a rule in the profile.</summary>
/// <param name="Rule">The place in its list.</param>
public sealed record RulePlace(Stage Stage, int Rule);

/// <summary>One cause and how many rows it hits: 38 rows with "auf Anfrage" are one finding and not 38.</summary>
/// <param name="Example">The first value it happened with.</param>
/// <param name="FirstRows">The numbers of the first few rows.</param>
public sealed record Finding(Stage Stage, string? FieldId, int? Rule, ProblemCode Code, decimal? Limit, bool Blocks, int Rows, string? Example, IReadOnlyList<int> FirstRows);

/// <summary>What one rule for whole rows has done in a run.</summary>
public sealed class RuleCount
{
    internal static readonly RuleCount None = new();

    /// <summary>The rows that came to it: none that a rule before it has left out.</summary>
    public int Reached { get; internal set; }

    /// <summary>The rows it has left out, changed or reported.</summary>
    public int Hits { get; internal set; }

    /// <summary>The rows with an error that a rule against duplicates has not compared.</summary>
    public int Ignored { get; internal set; }

    /// <summary>
    /// The articles that are gone altogether with the rows it has left out: a rule against duplicates had kept just this row of several. Whoever moves the rule in front of that one gets
    /// another row of the article.
    /// </summary>
    public int Lost { get; internal set; }
}

/// <summary>What happened in a run. Complete once all rows were taken.</summary>
public sealed class RunReport
{
    private const int RowsToName = 10;

    private readonly Dictionary<(Stage, string?, int?, ProblemCode, decimal?), Group> _groups = [];
    private readonly Dictionary<(Stage, int), RuleCount> _rules = [];

    /// <summary>Rows in the file.</summary>
    public int Read { get; private set; }

    /// <summary>Rows left out by a rule.</summary>
    public int Dropped { get; private set; }

    /// <summary>Rows with an error. They do not go out, all others do.</summary>
    public int HeldBack { get; private set; }

    /// <summary>Rows that go out.</summary>
    public int Good => Read - Dropped - HeldBack;

    /// <summary>Errors first, then hints, each with the most rows on top.</summary>
    public IReadOnlyList<Finding> Findings =>
        [.. _groups.Select(group => group.Value.ToFinding(group.Key)).OrderByDescending(finding => finding.Blocks).ThenByDescending(finding => finding.Rows)];

    /// <summary>Hears of every hit while the rows run: the number of the row, and the place of the rule. For whoever wants to show what a rule does and to which rows.</summary>
    public Action<int, Stage, int>? RuleHit { get; set; }

    /// <summary>Hears of every row that a rule leaves out, as it was at that moment, and of the rule. In the rows of the file the fields are not filled yet, so it has no values there.</summary>
    public Action<ResultRow, RulePlace>? LeftOut { get; set; }

    /// <summary>While <see cref="LeftOut"/> hears of a row that a rule against duplicates has left out: the number of the one that stays in its place.</summary>
    public int? StaysInstead { get; private set; }

    /// <summary>How many rows a rule has left out, changed or reported.</summary>
    /// <param name="rule">The place of the rule in its list.</param>
    public int HitsOf(Stage stage, int rule) => Of(stage, rule).Hits;

    /// <summary>What a rule has done. All of it is 0 when no row has come to it.</summary>
    /// <param name="rule">The place of the rule in its list.</param>
    public RuleCount Of(Stage stage, int rule) => _rules.GetValueOrDefault((stage, rule), RuleCount.None);

    internal void Reset()
    {
        _groups.Clear();
        _rules.Clear();
        Read = Dropped = HeldBack = 0;
    }

    internal void CountRow() => Read++;

    internal void CountDropped() => Dropped++;

    internal bool HearsOfLeftOut => LeftOut is not null;

    internal void Leave(ResultRow row, RulePlace rule, int? staysInstead)
    {
        StaysInstead = staysInstead;
        LeftOut?.Invoke(row, rule);
    }

    internal void CountReached(RulePlan rule) => Counted(rule).Reached++;

    internal void CountIgnored(RulePlan rule) => Counted(rule).Ignored++;

    internal void CountLost(RulePlan rule) => Counted(rule).Lost++;

    internal void CountHit(int row, RulePlan rule)
    {
        Counted(rule).Hits++;
        RuleHit?.Invoke(row, rule.Stage, rule.Index);
    }

    private RuleCount Counted(RulePlan rule)
    {
        if (!_rules.TryGetValue((rule.Stage, rule.Index), out var count))
        {
            _rules.Add((rule.Stage, rule.Index), count = new RuleCount());
        }

        return count;
    }

    internal void Take(ResultRow row)
    {
        HeldBack += row.HeldBack ? 1 : 0;
        foreach (var problem in row.Problems)
        {
            Add(row.Number, problem);
        }
    }

    /// <summary>For a row that is left out as well.</summary>
    internal void Add(int row, RowProblem problem)
    {
        var key = (problem.Stage, problem.FieldId, problem.Rule, problem.Problem.Code, problem.Problem.Limit);
        if (!_groups.TryGetValue(key, out var group))
        {
            _groups.Add(key, group = new Group(problem.Problem));
        }

        group.Add(row);
    }

    private sealed class Group(Problem first)
    {
        private readonly List<int> _first = [];
        private int _count;
        private int _last;

        /// <summary>Two tiers with the same problem are still one row.</summary>
        public void Add(int row)
        {
            if (row == _last)
            {
                return;
            }

            _last = row;
            _count++;
            if (_first.Count < RowsToName)
            {
                _first.Add(row);
            }
        }

        public Finding ToFinding((Stage Stage, string? Field, int? Rule, ProblemCode Code, decimal? Limit) key) =>
            new(key.Stage, key.Field, key.Rule, key.Code, key.Limit, first.Blocks, _count, first.Found, [.. _first]);
    }
}
