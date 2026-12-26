using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Running;

/// <summary>
/// Turns the rows of a file into rows of the user's fields. The rows come one at a time, so the size of the file does not matter.
/// A row with an error is held back and all others go on: one wrong cell never stops the list.
/// </summary>
public sealed class Transformation
{
    private readonly SourceTable _table;
    private readonly ColumnStyle[] _styles;
    private readonly FieldPlan[] _fields;
    private readonly List<RulePlan> _rowRules;
    private readonly List<RulePlan> _resultRules;
    private readonly SortedSet<string> _missingColumns = new(StringComparer.OrdinalIgnoreCase);
    private readonly SortedSet<string> _missingRules = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _missingFields = new(StringComparer.Ordinal);
    private readonly List<RulePlace> _idleRules = [];
    private readonly SortedSet<string> _idleSteps = new(StringComparer.Ordinal);
    private readonly TimeZoneInfo? _zone;
    private bool _prepared;

    /// <exception cref="TimeZoneNotFoundException">The time zone of the profile does not exist.</exception>
    public Transformation(SourceTable table, IReadOnlyList<TargetField> fields, Profile profile, RuleLibrary? library = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(profile);
        library ??= RuleLibrary.Empty;
        _table = table;
        _styles = Styles(table, fields, profile);
        _zone = profile.TimeZone is null ? null : TimeZoneInfo.FindSystemTimeZoneById(profile.TimeZone);
        Fields = fields;

        foreach (var mapping in profile.Fields.Where(mapping => fields.All(field => field.Id != mapping.FieldId)))
        {
            _missingFields.Add(mapping.FieldId);
        }

        _fields = [.. fields.Select(field => Plan(field, profile, library))];
        _rowRules = Plan(Stage.Rows, profile.RowRules, library);
        _resultRules = Plan(Stage.Result, profile.ResultRules, library);
    }

    public IReadOnlyList<TargetField> Fields { get; }

    /// <summary>Columns the profile speaks of and the file does not have. The fields behind them stay empty, so better ask before the list goes out.</summary>
    public IReadOnlyCollection<string> MissingColumns => _missingColumns;

    /// <summary>Saved rules the profile names and the library does not have. Fields with such a rule are an error in every row; a missing rule for rows does nothing.</summary>
    public IReadOnlyCollection<string> MissingRules => _missingRules;

    /// <summary>Ids of fields the profile speaks of and the target does not have.</summary>
    public IReadOnlyCollection<string> MissingFields => _missingFields;

    /// <summary>Rules that do nothing: sorting tiers in the rows of the file, filling from above in the finished rows, "contains" without a text.</summary>
    public IReadOnlyList<RulePlace> IdleRules => _idleRules;

    /// <summary>Ids of the shared steps that speak of another column. A shared step knows nothing but the value, so that part of it does nothing.</summary>
    public IReadOnlyCollection<string> IdleSteps => _idleSteps;

    /// <summary>All rows that no rule has left out, those with an error among them: see <see cref="ResultRow.HeldBack"/>.</summary>
    /// <param name="report">Starts anew and is complete after the last row.</param>
    public IEnumerable<ResultRow> Rows(RunReport? report = null)
    {
        Prepare();
        report?.Reset();
        var memory = new Memory(_rowRules.Count + _resultRules.Count);
        foreach (var row in _table.Rows())
        {
            report?.CountRow();
            if (Run(row, memory, report, stopAt: null) is not { } result)
            {
                report?.CountDropped();
                continue;
            }

            report?.Take(result);
            yield return result;
        }
    }

    /// <summary>Runs through all rows only to find out what is wrong with them.</summary>
    public RunReport Check()
    {
        var report = new RunReport();
        foreach (var _ in Rows(report))
        {
        }

        return report;
    }

    /// <summary>Shows for one row and one field how the value comes about.</summary>
    public ValueTrace Trace(ResultRow row, string fieldId)
    {
        ArgumentNullException.ThrowIfNull(row);
        var place = Array.FindIndex(_fields, field => field.Field.Id == fieldId);
        if (place < 0)
        {
            throw new ArgumentException($"There is no field {fieldId}.", nameof(fieldId));
        }

        var (plan, steps) = (_fields[place], new List<TracedStep>());
        var result = Compute(plan, row.Source.Cells, steps, out _);
        return new ValueTrace(plan.Column < 0 ? Value.Empty : row.Source.Cells[plan.Column], steps, result, row.Values[place]);
    }

    /// <summary>
    /// A column that proves nothing itself follows the others. The columns behind fields for numbers and dates are asked first. Article numbers like 4711.01 say nothing
    /// about prices, so columns behind texts are only asked for what cannot be one, and columns with the name of a number not at all.
    /// </summary>
    private static ColumnStyle[] Styles(SourceTable table, IReadOnlyList<TargetField> fields, Profile profile)
    {
        var numbers = new HashSet<int>();
        var dates = new HashSet<int>();
        var used = new HashSet<int>();
        foreach (var field in fields)
        {
            if (profile.Fields.LastOrDefault(mapping => mapping.FieldId == field.Id) is not { } mapping)
            {
                continue;
            }

            string?[] names = [mapping.Column, .. mapping.Steps.OfType<WhenEmptyColumn>().Where(step => !step.Off).Select(step => step.Column)];
            foreach (var place in names.OfType<string>().Select(table.IndexOf).Where(place => place >= 0))
            {
                used.Add(place);
                _ = field.Type switch
                {
                    FieldType.WholeNumber or FieldType.Number or FieldType.Money => numbers.Add(place),
                    FieldType.Date or FieldType.DateTime => dates.Add(place),
                    _ => false,
                };
            }
        }

        var others = Enumerable.Range(0, table.Columns.Count).Where(place => !table.Columns[place].HoldsCodes).ToLookup(used.Contains);
        var file = FileStyle.Vote(Scouts(numbers.Union(dates)), unused: Scouts(others[false]), texts: Scouts(others[true].Except(numbers).Except(dates)), table.UsualNumbers);
        return [.. table.Columns.Select((column, place) => column.Scout.Decide(profile.Numbers, profile.Dates, file, numbers.Contains(place)))];

        StyleScout[] Scouts(IEnumerable<int> places) => [.. places.Select(place => table.Columns[place].Scout)];
    }

    private FieldPlan Plan(TargetField field, Profile profile, RuleLibrary library)
    {
        var mapping = profile.Fields.LastOrDefault(mapping => mapping.FieldId == field.Id);
        if (mapping is null)
        {
            return new FieldPlan(field, -1, [], []);
        }

        var shared = new List<StepPlan>();
        if (mapping.Column is not null && (profile.SharedForAllFields || field.Type is FieldType.Text or FieldType.Gtin))
        {
            foreach (var step in profile.SharedSteps.Where(step => !step.Step.Off && !mapping.WithoutShared.Contains(step.Id)))
            {
                shared.Add(new StepPlan(step.Step, Resolve(step.Step, library, [])));
                if (shared[^1].Steps.Any(inner => OtherColumn(inner) is not null))
                {
                    _idleSteps.Add(step.Id);
                }
            }
        }

        var own = mapping.Steps.Where(step => !step.Off).Select(step => new StepPlan(step, Resolve(step, library, []))).ToList();
        foreach (var column in own.SelectMany(step => step.Steps).Select(OtherColumn).OfType<string>())
        {
            Place(column);
        }

        return new FieldPlan(field, mapping.Column is null ? -1 : Place(mapping.Column), shared, own);
    }

    private static string? OtherColumn(Step step) => step switch
    {
        AppendColumn append => append.Column,
        WhenEmptyColumn other => other.Column,
        _ => null,
    };

    /// <summary>Puts the steps of the library in the place of their name. A rule that is missing or calls itself stays and becomes an error at every value.</summary>
    private IReadOnlyList<Step> Resolve(Step step, RuleLibrary library, IReadOnlyList<string> callers)
    {
        switch (step)
        {
            case SavedSteps saved when library.Steps.TryGetValue(saved.Name, out var steps) && !callers.Contains(saved.Name):
                return [.. steps.Where(inner => !inner.Off).SelectMany(inner => Resolve(inner, library, [.. callers, saved.Name]))];
            case SavedSteps saved:
                _missingRules.Add(saved.Name);
                return [step];
            default:
                return [step];
        }
    }

    private int Place(string column)
    {
        var place = _table.IndexOf(column);
        if (place < 0)
        {
            _missingColumns.Add(column);
        }

        return place;
    }

    private List<RulePlan> Plan(Stage stage, IReadOnlyList<RowRule> rules, RuleLibrary library)
    {
        var plans = new List<RulePlan>();
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule.Off)
            {
                continue;
            }

            if (rule is SavedRowRule saved)
            {
                if (!library.Rows.TryGetValue(saved.Name, out var found) || found is SavedRowRule)
                {
                    _missingRules.Add(saved.Name);
                    continue;
                }

                rule = found;
                if (rule.Off)
                {
                    continue;
                }
            }

            var names = rule switch
            {
                DropWhen { Condition.IsUnfinished: true } or KeepWhen { Condition.IsUnfinished: true } or ReportWhen { Condition.IsUnfinished: true } or ReportHigher { Of.Count: 0 } => [],
                DropWhen drop => [drop.Condition.Of],
                KeepWhen keep => [keep.Condition.Of],
                ReportWhen report => [report.Condition.Of],
                ReportHigher higher => [higher.Than, .. higher.Of],
                DropRepeated repeated => [repeated.Of],
                FillFromAbove fill when stage == Stage.Rows => [fill.Column],
                SortTiers sort when stage == Stage.Result => sort.Tiers.SelectMany(tier => new[] { tier.Quantity, tier.Price }).ToArray(),
                _ => Array.Empty<string>(),
            };
            if (names.Length == 0)
            {
                _idleRules.Add(new RulePlace(stage, i));
                continue;
            }

            var places = Array.ConvertAll(names, name => stage == Stage.Rows ? Place(name) : FieldPlace(name));

            // without its column a rule would leave out every row or none, so it does nothing and the column is named as missing
            if (!places.Contains(-1))
            {
                // sorting can put a row right or break it, and only a row that goes out may push out another one with the same number
                var at = plans.Count;
                while (rule is SortTiers && at > 0 && plans[at - 1].Rule is DropRepeated)
                {
                    at--;
                }

                plans.Insert(at, new RulePlan(rule, stage, i, places, _rowRules is null ? plans.Count : _rowRules.Count + plans.Count));
            }
        }

        return plans;
    }

    private int FieldPlace(string id)
    {
        var place = Array.FindIndex(_fields, field => field.Field.Id == id);
        if (place < 0)
        {
            _missingFields.Add(id);
        }

        return place;
    }

    /// <summary>Which of several rows with the same number is the last one is only known after all rows were seen.</summary>
    private void Prepare()
    {
        if (_prepared)
        {
            return;
        }

        foreach (var plan in _rowRules.Concat(_resultRules).Where(plan => plan.Rule is DropRepeated { Keep: Occurrence.Last }))
        {
            var last = new Dictionary<string, int>(StringComparer.Ordinal);
            var memory = new Memory(_rowRules.Count + _resultRules.Count) { Collect = last };
            foreach (var row in _table.Rows())
            {
                Run(row, memory, report: null, stopAt: plan);
            }

            plan.LastRows = last;
        }

        _prepared = true;
    }

    /// <summary>One row from the cells to the fields, null when a rule leaves it out.</summary>
    private ResultRow? Run(SourceRow row, Memory memory, RunReport? report, RulePlan? stopAt)
    {
        var problems = new List<RowProblem>();
        if (row.TooManyCells)
        {
            // behind the surplus cell everything stands in the wrong column: no rule may look at it, and no row below may take it over
            problems.Add(new RowProblem(Stage.Rows, null, null, new Problem(ProblemCode.TooManyCells)));
            Array.Fill(memory.Above, FillFromAbove.Unknown);
        }

        Hint(row.TooFewCells, ProblemCode.TooFewCells);
        Hint(row.RepeatedNumber, ProblemCode.RepeatedNumber);
        Hint(row.MergedAcross, ProblemCode.MergedAcross);

        var cells = row.Cells.ToArray();
        if (!Pass(_rowRules, cells, _styles))
        {
            return null;
        }

        var values = new Value[_fields.Length];
        var styles = new ColumnStyle[_fields.Length];
        for (var i = 0; i < _fields.Length; i++)
        {
            var outcome = Compute(_fields[i], cells, steps: null, out styles[i]);
            values[i] = outcome.Value;
            if (outcome.Problem is not null)
            {
                problems.Add(new RowProblem(Stage.Field, _fields[i].Field.Id, null, outcome.Problem));
            }
        }

        return Pass(_resultRules, values, styles) ? new ResultRow(row with { Cells = cells }, values, problems) : null;

        void Hint(bool applies, ProblemCode code)
        {
            if (applies)
            {
                problems.Add(new RowProblem(Stage.Rows, null, null, new Problem(code)));
            }
        }

        bool Pass(List<RulePlan> rules, Value[] from, ColumnStyle[] written) =>
            row.TooManyCells || rules.TrueForAll(rule => Apply(rule, row.Number, from, written, problems, memory, report, stopAt));
    }

    /// <param name="style">How the value writes numbers and dates when it is still a text.</param>
    private Outcome Compute(FieldPlan plan, IReadOnlyList<Value> cells, List<TracedStep>? steps, out ColumnStyle style)
    {
        // a field nobody has thought of yet stays empty, unless it must not
        var context = new StepContext(
            plan.Column < 0 ? ColumnStyle.Default : _styles[plan.Column],
            _zone,
            name => _table.IndexOf(name) is var place and >= 0 ? (cells[place], _styles[place]) : null) { Alone = true, DayOnly = plan.Field.Type == FieldType.Date };
        Outcome value = plan.Column < 0 ? Value.Empty : cells[plan.Column];
        foreach (var step in plan.Shared)
        {
            foreach (var inner in step.Steps)
            {
                value = value.Problem is null && !value.Value.IsBlank ? inner.Apply(value.Value, context) : value;
            }

            steps?.Add(new TracedStep(step.Shown, Shared: true, value));
        }

        context.Alone = false;
        foreach (var step in plan.Own)
        {
            foreach (var inner in step.Steps)
            {
                value = value.Problem is null ? inner.Apply(value.Value, context) : value;
            }

            steps?.Add(new TracedStep(step.Shown, Shared: false, value));
        }

        style = context.Typed ? ColumnStyle.Default : context.Style;
        return value.Problem is null ? FieldConverter.Convert(plan.Field, value.Value, context) : value;
    }

    /// <returns>False when the row is left out.</returns>
    private bool Apply(RulePlan plan, int row, Value[] values, ColumnStyle[] styles, List<RowProblem> problems, Memory memory, RunReport? report, RulePlan? stopAt)
    {
        var place = plan.Places[0];

        // a row with an error does not go out, so it must not take the place of a good one with the same number, and two #N/A are not the same number
        var counts = values[place] is { IsBlank: false, Kind: not ValueKind.Error } && !problems.Exists(problem => problem.Problem.Blocks);
        if (ReferenceEquals(plan, stopAt))
        {
            if (counts)
            {
                memory.Collect![values[place].AsText().Trim()] = row;
            }

            return false;
        }

        switch (plan.Rule)
        {
            case DropWhen drop:
                return !Holds(drop.Condition, otherwise: false) || LeaveOut(drop.Condition);

            case KeepWhen keep:
                return Holds(keep.Condition, otherwise: true) || LeaveOut(keep.Condition);

            case ReportWhen report2:
                return !Holds(report2.Condition, otherwise: false) || Report(ProblemCode.Reported, place);

            case ReportHigher:
                var than = AmountOf(place);
                var higher = false;
                foreach (var other in plan.Places.Skip(1))
                {
                    if (AmountOf(other) is not { } amount || than is not { } limit)
                    {
                        continue;
                    }

                    if (amount.Text.FitsUnitOf(limit.Text))
                    {
                        higher |= amount.Number > limit.Number;
                    }
                    else
                    {
                        Report(ProblemCode.NotComparable, other);
                    }
                }

                return !higher || Report(ProblemCode.Reported, place);

            case DropRepeated repeated:
                if (!counts)
                {
                    return true;
                }

                var key = values[place].AsText().Trim();
                var stays = repeated.Keep == Occurrence.First ? memory.Seen(plan.Slot).Add(key) : plan.LastRows![key] == row;
                return stays || Hit(goesOn: false);

            case FillFromAbove:
                if (!values[place].IsBlank)
                {
                    memory.Above[plan.Slot] = values[place];
                }
                else if (!memory.Above[plan.Slot].IsBlank)
                {
                    values[place] = memory.Above[plan.Slot];
                    Hit(goesOn: true);
                }

                return true;

            case SortTiers:
                return !Array.TrueForAll(plan.Places, Knows) || !Sort(plan.Places, values, styles, problems, index => AmountOf(index)?.Number) || Hit(goesOn: true);

            default:
                return true;
        }

        // a value that could not be read is not empty: the row is held back and reported, no rule may make it vanish
        bool Knows(int index) => plan.Stage == Stage.Rows
            || !problems.Exists(problem => problem.Stage == Stage.Field && problem.FieldId == _fields[index].Field.Id && problem.Problem is { Blocks: true, Code: not ProblemCode.Missing });

        bool Holds(Condition condition, bool otherwise)
        {
            if (!Knows(place))
            {
                return otherwise;
            }

            var holds = condition.Holds(values[place], styles[place], _zone);
            if (holds is null || (holds != otherwise && !values[place].IsBlank && condition.AsksForValue && IsUnsure(place)))
            {
                Report(ProblemCode.NotComparable, place);
                return otherwise;
            }

            return holds.Value;
        }

        // a field that may be another number or another day makes no row vanish
        bool IsUnsure(int index) => plan.Rule is DropWhen or KeepWhen && (Has(index, ProblemCode.NumberUnsure) || Has(index, ProblemCode.DateUnsure));

        bool Has(int index, ProblemCode hint) => plan.Stage == Stage.Result && problems.Exists(problem => problem.FieldId == _fields[index].Field.Id && problem.Problem.Code == hint);

        // the hint about the time zone stands at the field, and with the row nobody would see it
        bool LeaveOut(Condition condition)
        {
            DateReader.Read(values[place], styles[place].Dates, _zone, dayOnly: false, out var zoneIgnored);
            if (condition.AsksForValue && (zoneIgnored || Has(place, ProblemCode.TimeZoneIgnored)))
            {
                report?.Add(row, new RowProblem(plan.Stage, null, plan.Index, new Problem(ProblemCode.TimeZoneIgnored, values[place].AsText())));
            }

            return Hit(goesOn: false);
        }

        Amount? AmountOf(int index)
        {
            var amount = Comparer.AmountOf(values[index], styles[index]);
            if (amount is null && !values[index].IsBlank)
            {
                Report(ProblemCode.NotComparable, index);
            }

            return amount;
        }

        bool Hit(bool goesOn)
        {
            report?.CountHit(plan.Stage, plan.Index);
            return goesOn;
        }

        bool Report(ProblemCode code, int index)
        {
            problems.Add(new RowProblem(plan.Stage, null, plan.Index, new Problem(code, values[index].AsText())));
            return code == ProblemCode.NotComparable || Hit(goesOn: true);
        }
    }

    /// <summary>
    /// Smallest quantity first, then the prices without a quantity. Tiers that say nothing come last, and many programs write them as 0 pieces for 0,00. False when all was in order.
    /// </summary>
    private bool Sort(int[] places, Value[] values, ColumnStyle[] styles, List<RowProblem> problems, Func<int, decimal?> number)
    {
        var tiers = places.Chunk(2).Select(pair => (Places: pair, Number: number(pair[0]), Unused: Array.TrueForAll(pair, IsNothing))).ToList();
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
            var outcome = FieldConverter.Convert(_fields[to].Field, value, new StepContext(style, _zone, _ => null));
            (values[to], styles[to]) = (outcome.Value, style);
            var now = hints.Append(outcome.Problem).OfType<Problem>().DistinctBy(problem => problem.Code);
            problems.AddRange(now.Select(problem => new RowProblem(Stage.Field, _fields[to].Field.Id, null, problem)));
        }

        return true;

        bool IsNothing(int place) => values[place].IsBlank || Comparer.AmountOf(values[place], styles[place])?.Number == 0;

        bool IsOf(RowProblem problem, int place) => problem.FieldId == _fields[place].Field.Id;

        List<Problem> HintsOf(int place) => [.. problems.Where(problem => IsOf(problem, place) && !problem.Problem.Blocks).Select(problem => problem.Problem)];
    }

    private sealed record StepPlan(Step Shown, IReadOnlyList<Step> Steps);

    private sealed record FieldPlan(TargetField Field, int Column, IReadOnlyList<StepPlan> Shared, IReadOnlyList<StepPlan> Own);

    /// <param name="Index">The place in the list of the profile.</param>
    /// <param name="Places">The columns or fields the rule speaks of.</param>
    /// <param name="Slot">The place in the memory of a run.</param>
    private sealed record RulePlan(RowRule Rule, Stage Stage, int Index, int[] Places, int Slot)
    {
        /// <summary>For every number the last row that has it.</summary>
        public Dictionary<string, int>? LastRows { get; set; }
    }

    /// <summary>What the rules remember from row to row.</summary>
    private sealed class Memory(int rules)
    {
        private readonly HashSet<string>?[] _seen = new HashSet<string>?[rules];

        public Value[] Above { get; } = new Value[rules];

        /// <summary>Filled while <see cref="Prepare"/> looks for the last rows.</summary>
        public Dictionary<string, int>? Collect { get; init; }

        public HashSet<string> Seen(int slot) => _seen[slot] ??= new HashSet<string>(StringComparer.Ordinal);
    }
}
