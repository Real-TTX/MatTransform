using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Running;

/// <summary>A rule of the profile, ready to run.</summary>
/// <param name="Index">The place in the list of the profile.</param>
/// <param name="Places">The columns or fields the rule speaks of.</param>
/// <param name="Slot">The place in the memory of a run.</param>
internal sealed record RulePlan(RowRule Rule, Stage Stage, int Index, int[] Places, int Slot);

/// <summary>What the rules remember from row to row.</summary>
/// <param name="lastRows">For every rule that keeps the last one: the last row with each number. It is learned before the rows run.</param>
internal sealed class RuleMemory(int rules, IReadOnlyDictionary<int, Dictionary<string, int>> lastRows)
{
    private readonly Dictionary<string, int>?[] _firstRows = new Dictionary<string, int>?[rules];
    private readonly HashSet<string>?[] _beaten = new HashSet<string>?[rules];
    private readonly Dictionary<string, Loss>?[] _losses = new Dictionary<string, Loss>?[rules];
    private readonly string?[] _winner = new string?[rules];

    public Value[] Above { get; } = new Value[rules];

    public Dictionary<string, int> LastRows(int slot) => lastRows[slot];

    public Dictionary<string, int> FirstRows(int slot) => _firstRows[slot] ??= new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>The row that stays in the place of this one, when a rule against duplicates has left it out.</summary>
    public int? StaysInstead { get; private set; }

    /// <summary>The next row begins.</summary>
    public void Next()
    {
        Array.Clear(_winner);
        StaysInstead = null;
    }

    /// <summary>The row stays in the place of all others with its number.</summary>
    public void Win(int slot, string number) => _winner[slot] = number;

    /// <summary>The row goes, because another one with its number stays or has stayed.</summary>
    public void Beat(int slot, string number, int winner, RunReport report)
    {
        StaysInstead = winner;
        (_beaten[slot] ??= new HashSet<string>(StringComparer.Ordinal)).Add(number);
        if (_losses[slot] is { } losses && losses.Remove(number, out var loss))
        {
            loss.Count(report);
        }
    }

    /// <summary>A rule leaves the row out. When it has thrown out others with its number before that, or will still do so, nothing is left of the article.</summary>
    public void Lose(RulePlan by, RunReport report)
    {
        var loss = new Loss(by);
        for (var slot = 0; slot < rules; slot++)
        {
            if (_winner[slot] is { } number)
            {
                if (_beaten[slot]?.Contains(number) == true)
                {
                    loss.Count(report);
                }
                else
                {
                    (_losses[slot] ??= new Dictionary<string, Loss>(StringComparer.Ordinal))[number] = loss;
                }
            }
        }
    }

    /// <summary>One row is one article, also when two rules have looked for duplicates.</summary>
    private sealed class Loss(RulePlan by)
    {
        private bool _isCounted;

        public void Count(RunReport report)
        {
            if (!_isCounted)
            {
                report.CountLost(by);
                _isCounted = true;
            }
        }
    }
}

/// <summary>One row on its way through the rules of one stage. A value that could not be read is not empty: no rule may make its row vanish.</summary>
/// <param name="values">The cells or the finished fields. A rule may change them.</param>
/// <param name="styles">How each of them writes numbers and dates when it is still a text.</param>
/// <param name="fields">The fields behind the values, empty for the cells of the file.</param>
internal sealed class RuleRun(
    int row, Value[] values, ColumnStyle[] styles, IReadOnlyList<TargetField> fields, List<RowProblem> problems, RuleMemory memory, RunReport? report, TimeZoneInfo? zone)
{
    /// <returns>False when the row is left out.</returns>
    public bool Apply(RulePlan plan) => plan.Rule switch
    {
        DropWhen drop => !Holds(plan, drop.Condition, otherwise: false) || LeaveOut(plan, drop.Condition),
        KeepWhen keep => Holds(plan, keep.Condition, otherwise: true) || LeaveOut(plan, keep.Condition),
        ReportWhen rule => !Holds(plan, rule.Condition, otherwise: false) || Report(plan, ProblemCode.Reported, plan.Places[0]),
        ReportHigher => !IsHigher(plan) || Report(plan, ProblemCode.Reported, plan.Places[0]),
        DropRepeated repeated => !IsCompared(plan) || Stays(plan, repeated.Keep) || Hit(plan, goesOn: false),
        FillFromAbove => !Fill(plan) || Hit(plan, goesOn: true),
        SortTiers => !Array.TrueForAll(plan.Places, IsKnown) || !Sort(plan) || Hit(plan, goesOn: true),
        _ => true,
    };

    /// <summary>Notes the row as the last one with its number, as long as no later one has it.</summary>
    public void Remember(RulePlan plan)
    {
        if (IsNumbered(plan) && !IsWrong)
        {
            memory.LastRows(plan.Slot)[Number(plan)] = row;
        }
    }

    /// <summary>A row with an error does not go out, so it must not take the place of a good one with the same number.</summary>
    private bool IsCompared(RulePlan plan)
    {
        if (!IsNumbered(plan))
        {
            return false;
        }

        if (IsWrong)
        {
            report?.CountIgnored(plan);
            return false;
        }

        return true;
    }

    /// <summary>Two #N/A are not the same number.</summary>
    private bool IsNumbered(RulePlan plan) => values[plan.Places[0]] is { IsBlank: false, Kind: not ValueKind.Error };

    private bool IsWrong => problems.Exists(problem => problem.Problem.Blocks);

    private bool Stays(RulePlan plan, Occurrence keep)
    {
        var number = Number(plan);
        var rows = keep == Occurrence.First ? memory.FirstRows(plan.Slot) : memory.LastRows(plan.Slot);
        if (!rows.TryGetValue(number, out var winner))
        {
            rows.Add(number, winner = row);
        }

        if (winner == row)
        {
            memory.Win(plan.Slot, number);
        }
        else if (report is not null)
        {
            memory.Beat(plan.Slot, number, winner, report);
        }

        return winner == row;
    }

    private string Number(RulePlan plan) => values[plan.Places[0]].AsText().Trim();

    private bool Holds(RulePlan plan, Condition condition, bool otherwise)
    {
        var place = plan.Places[0];
        if (!IsKnown(place))
        {
            return otherwise;
        }

        // a field that may be another number or another day makes no row vanish
        var holds = condition.Holds(values[place], styles[place], zone);
        var isUnsure = plan.Rule is DropWhen or KeepWhen && condition.AsksForValue && !values[place].IsBlank && (Has(place, ProblemCode.NumberUnsure) || Has(place, ProblemCode.DateUnsure));
        if (holds is null || (holds != otherwise && isUnsure))
        {
            Report(plan, ProblemCode.NotComparable, place);
            return otherwise;
        }

        return holds.Value;
    }

    /// <summary>The hint about the time zone stands at the field, and with the row nobody would see it. In a finished field the zone has a part in the text as well.</summary>
    private bool LeaveOut(RulePlan plan, Condition condition)
    {
        var place = plan.Places[0];
        DateReader.Read(values[place], styles[place].Dates, zone, dayOnly: false, out var zoneIgnored);
        if ((zoneIgnored && condition.AsksForDay) || (condition.AsksForValue && Has(place, ProblemCode.TimeZoneIgnored)))
        {
            report?.Add(row, new RowProblem(plan.Stage, null, plan.Index, new Problem(ProblemCode.TimeZoneIgnored, values[place].AsText())));
        }

        return Hit(plan, goesOn: false);
    }

    /// <summary>One of the numbers is higher than the first one. Those that cannot be compared are named.</summary>
    private bool IsHigher(RulePlan plan)
    {
        var than = AmountOf(plan, plan.Places[0]);
        var higher = false;
        foreach (var other in plan.Places.Skip(1))
        {
            if (AmountOf(plan, other) is not { } amount || than is not { } limit)
            {
                continue;
            }

            if (amount.Text.FitsUnitOf(limit.Text))
            {
                higher |= amount.Number > limit.Number;
            }
            else
            {
                Report(plan, ProblemCode.NotComparable, other);
            }
        }

        return higher;
    }

    /// <returns>True when the cell was empty and has a value now.</returns>
    private bool Fill(RulePlan plan)
    {
        var place = plan.Places[0];
        if (!values[place].IsBlank)
        {
            memory.Above[plan.Slot] = values[place];
            return false;
        }

        if (memory.Above[plan.Slot].IsBlank)
        {
            return false;
        }

        values[place] = memory.Above[plan.Slot];
        return true;
    }

    /// <summary>Smallest quantity first, then the prices without a quantity. Tiers that say nothing come last, and many programs write them as 0 pieces for 0,00.</summary>
    /// <returns>False when all was in order.</returns>
    private bool Sort(RulePlan plan)
    {
        var places = plan.Places;
        var tiers = places.Chunk(2).Select(pair => (Places: pair, Number: AmountOf(plan, pair[0])?.Number, Unused: Array.TrueForAll(pair, IsNothing))).ToList();
        var sorted = tiers.OrderBy(tier => tier.Unused ? 2 : tier.Number is null ? 1 : 0).ThenBy(tier => tier.Unused ? null : tier.Number).ToList();
        if (sorted.SequenceEqual(tiers))
        {
            return false;
        }

        // a hint moves along with its value; the only error there can be, a missing value, is looked for again
        var moves = places.Zip(sorted.SelectMany(tier => tier.Places), (to, from) => (To: to, Value: values[from], Style: styles[from], Hints: HintsOf(from))).ToList();
        problems.RemoveAll(problem => Array.Exists(places, place => IsOf(problem, place)));
        foreach (var (to, value, style, hints) in moves)
        {
            // the value was checked for another field, and this one may have other limits
            var moved = FieldConverter.Convert(fields[to], value, new StepContext(style, zone, _ => null));
            (values[to], styles[to]) = (moved.Value, style);
            problems.AddRange(hints.Concat(moved.Problems).DistinctBy(problem => problem.Code).Select(problem => new RowProblem(Stage.Field, fields[to].Id, null, problem)));
        }

        return true;

        bool IsNothing(int place) => values[place].IsBlank || Comparer.AmountOf(values[place], styles[place])?.Number == 0;

        List<Problem> HintsOf(int place) => [.. problems.Where(problem => IsOf(problem, place) && !problem.Problem.Blocks).Select(problem => problem.Problem)];
    }

    /// <summary>The number of a cell or a field. When there is something else in it, the rule says so.</summary>
    private Amount? AmountOf(RulePlan plan, int place)
    {
        var amount = Comparer.AmountOf(values[place], styles[place]);
        if (amount is null && !values[place].IsBlank)
        {
            Report(plan, ProblemCode.NotComparable, place);
        }

        return amount;
    }

    /// <summary>The field could be read, or it is just empty.</summary>
    private bool IsKnown(int place) => !problems.Exists(problem => IsOf(problem, place) && problem.Problem is { Blocks: true, Code: not ProblemCode.Missing });

    private bool Has(int place, ProblemCode hint) => problems.Exists(problem => IsOf(problem, place) && problem.Problem.Code == hint);

    private bool IsOf(RowProblem problem, int place) => fields.Count > 0 && problem.FieldId == fields[place].Id;

    private bool Hit(RulePlan plan, bool goesOn)
    {
        report?.CountHit(row, plan);
        return goesOn;
    }

    /// <returns>True: a report takes no row away.</returns>
    private bool Report(RulePlan plan, ProblemCode code, int place)
    {
        problems.Add(new RowProblem(plan.Stage, null, plan.Index, new Problem(code, values[place].AsText())));
        return code == ProblemCode.NotComparable || Hit(plan, goesOn: true);
    }
}
