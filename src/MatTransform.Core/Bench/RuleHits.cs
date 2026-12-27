using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;

namespace MatTransform.Core.Bench;

/// <summary>Counts beside a run what each rule for rows does, and remembers the first rows of each.</summary>
internal sealed class RuleHits
{
    private const int RowsToName = 10;

    private readonly RunReport _report;
    private readonly Dictionary<(Stage, int), Hits> _hits = [];
    private bool _isNew;

    public RuleHits(RunReport report)
    {
        _report = report;
        report.RuleHit = (row, stage, rule) => _isNew |= Of(stage, rule).Add(row);
        report.LeftOut = (row, rule) =>
        {
            Of(rule.Stage, rule.Rule).Dropped++;
            OnLeftOut?.Invoke(row, rule, _isNew);
            _isNew = false;
        };
    }

    /// <summary>Hears of every row that is left out, and whether it is one of the first of a rule.</summary>
    public Action<ResultRow, RulePlace, bool>? OnLeftOut { get; init; }

    public IReadOnlyList<RuleTally> Result(Profile profile) =>
    [
        .. new[] { RuleStage.Rows, RuleStage.Result }.SelectMany(stage => RuleEdit.Of(profile, stage).Select((_, rule) => (Stage: stage.ForEngine(), Rule: rule)))
            .Where(place => _hits.ContainsKey(place)).Select(place => new RuleTally(place.Stage, place.Rule, _report.HitsOf(place.Stage, place.Rule), _hits[place].Dropped, _hits[place].First)),
    ];

    /// <summary>Whether the row that has just come by is one of the first of a rule. Asked once for every row that stays.</summary>
    public bool TakeNew()
    {
        var isNew = _isNew;
        _isNew = false;
        return isNew;
    }

    private Hits Of(Stage stage, int rule)
    {
        if (!_hits.TryGetValue((stage, rule), out var hits))
        {
            _hits.Add((stage, rule), hits = new Hits());
        }

        return hits;
    }

    private sealed class Hits
    {
        private readonly List<int> _first = [];

        public int Dropped { get; set; }

        public IReadOnlyList<int> First => _first;

        public bool Add(int row)
        {
            if (_first.Count >= RowsToName)
            {
                return false;
            }

            _first.Add(row);
            return true;
        }
    }
}
