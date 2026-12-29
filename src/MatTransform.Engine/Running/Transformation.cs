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

    /// <summary>What <see cref="LastRows"/> has found out about the file, so that it is asked only once.</summary>
    private IReadOnlyDictionary<int, Dictionary<string, int>>? _lastRows;

    /// <exception cref="TimeZoneNotFoundException">The time zone of the profile does not exist.</exception>
    public Transformation(SourceTable table, IReadOnlyList<TargetField> fields, Profile profile, RuleLibrary? library = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(profile);
        library ??= RuleLibrary.Empty;
        _table = table;
        _zone = profile.TimeZone is null ? null : TimeZoneInfo.FindSystemTimeZoneById(profile.TimeZone);
        Fields = fields;

        foreach (var mapping in profile.Fields.Where(mapping => fields.All(field => field.Id != mapping.FieldId)))
        {
            _missingFields.Add(mapping.FieldId);
        }

        _fields = [.. fields.Select(field => Plan(field, profile, library))];
        _styles = Styles(profile);
        _rowRules = Plan(Stage.Rows, profile.RowRules, library, firstSlot: 0);
        _resultRules = Plan(Stage.Result, profile.ResultRules, library, firstSlot: _rowRules.Count);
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
    public IEnumerable<ResultRow> Rows(RunReport? report = null) => Run(_table.Rows(), isWholeFile: true, report);

    /// <summary>
    /// The same with these rows as the file, for a look at a part of it. Several of these may run at the same time and in turns: they share nothing. Rules that compare rows know of
    /// no others, so of three rows with one number the first or the last one of these stays.
    /// </summary>
    /// <param name="rows">Rows of the table this was made with. They are gone through once, and once more for every rule that keeps the last one of several.</param>
    /// <param name="report">Starts anew and is complete after the last row.</param>
    /// <param name="areAll">These are all rows of the file, only that somebody looks at them on the way. What is learned about them is kept for the next time.</param>
    public IEnumerable<ResultRow> Rows(IEnumerable<SourceRow> rows, RunReport? report = null, bool areAll = false)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return Run(rows, areAll, report);
    }

    /// <summary>For whoever goes over the rows of the file himself: so two profiles run side by side, and the file is read once.</summary>
    /// <param name="rows">All rows of the file. They are gone through here once for every rule that keeps the last one of several, and otherwise not at all.</param>
    /// <returns>Takes the rows, one after the other in the order of the file. Null for a row that a rule leaves out.</returns>
    public Func<SourceRow, ResultRow?> Start(IEnumerable<SourceRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return Start(rows, isWholeFile: true, report: null);
    }

    private Func<SourceRow, ResultRow?> Start(IEnumerable<SourceRow> rows, bool isWholeFile, RunReport? report)
    {
        report?.Reset();
        var memory = NewMemory(isWholeFile ? _lastRows ??= LastRows(rows) : LastRows(rows));
        return row =>
        {
            report?.CountRow();
            var result = Run(row, memory, report, stopAt: null);
            if (result is null)
            {
                report?.CountDropped();
            }
            else
            {
                report?.Take(result);
            }

            return result;
        };
    }

    private IEnumerable<ResultRow> Run(IEnumerable<SourceRow> rows, bool isWholeFile, RunReport? report)
    {
        var next = Start(rows, isWholeFile, report);
        foreach (var row in rows)
        {
            if (next(row) is { } result)
            {
                yield return result;
            }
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
        var result = Compute(plan, row.Source.Cells, steps);
        return new ValueTrace(plan.Column < 0 ? Value.Empty : row.Source.Cells[plan.Column], steps, new Outcome(result.Value, result.Problems.FirstOrDefault()), row.Values[place]);
    }

    /// <summary>
    /// A column that proves nothing itself follows the others, and what the profile makes of them says how much they count. Steps from the library are part of the fields here.
    /// </summary>
    private ColumnStyle[] Styles(Profile profile)
    {
        var numbers = new HashSet<int>();
        var whole = new HashSet<int>();
        var dates = new HashSet<int>();
        var used = new HashSet<int>();
        foreach (var field in _fields)
        {
            used.UnionWith(field.Used);
            if (field.WantsNumber)
            {
                numbers.UnionWith(field.Sources);
                whole.UnionWith(field.WantsWhole ? field.Sources : []);
            }
            else if (field.Field.Type is FieldType.Date or FieldType.DateTime)
            {
                dates.UnionWith(field.Sources);
            }
        }

        var file = FileStyle.Vote([.. _table.Columns.Select((column, place) => (column.Scout.Style, column.Scout.VoiceFor(UseOf(place))))], _table.UsualNumbers);
        return [.. _table.Columns.Select((column, place) => column.Scout.Style.Decide(profile.Numbers, profile.Dates, file, numbers.Contains(place), whole.Contains(place)))];

        Voice UseOf(int place) => numbers.Contains(place) || dates.Contains(place) ? Voice.Field : used.Contains(place) ? Voice.Text : Voice.Unused;
    }

    private FieldPlan Plan(TargetField field, Profile profile, RuleLibrary library)
    {
        var mapping = profile.Fields.LastOrDefault(mapping => mapping.FieldId == field.Id);
        if (mapping is null)
        {
            return new FieldPlan(field, -1, [], [], [], []);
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
        var others = own.SelectMany(step => step.Steps).Where(step => OtherColumn(step) is not null).Select(step => (Step: step, Place: Place(OtherColumn(step)!))).ToList();
        var column = mapping.Column is null ? -1 : Place(mapping.Column);
        return new FieldPlan(
            field,
            column,
            shared,
            own,
            Sources: [.. others.Where(other => other.Step is WhenEmptyColumn).Select(other => other.Place).Prepend(column).Where(place => place >= 0)],
            Used: [.. others.Select(other => other.Place).Prepend(column).Where(place => place >= 0)]);
    }

    /// <summary>The column a step speaks of besides the one of the field.</summary>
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

    /// <param name="firstSlot">The rules before this list have their places in the memory of a run up to here.</param>
    private List<RulePlan> Plan(Stage stage, IReadOnlyList<RowRule> rules, RuleLibrary library, int firstSlot)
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

                plans.Insert(at, new RulePlan(rule, stage, i, places, firstSlot + plans.Count));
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
    private Dictionary<int, Dictionary<string, int>> LastRows(IEnumerable<SourceRow> rows)
    {
        var found = new Dictionary<int, Dictionary<string, int>>();
        foreach (var plan in _rowRules.Concat(_resultRules).Where(plan => plan.Rule is DropRepeated { Keep: Occurrence.Last }))
        {
            found.Add(plan.Slot, new Dictionary<string, int>(StringComparer.Ordinal));
            var memory = NewMemory(found);
            foreach (var row in rows)
            {
                Run(row, memory, report: null, stopAt: plan);
            }
        }

        return found;
    }

    private RuleMemory NewMemory(IReadOnlyDictionary<int, Dictionary<string, int>> lastRows) => new(_rowRules.Count + _resultRules.Count, lastRows);

    /// <summary>One row from the cells to the fields, null when a rule leaves it out.</summary>
    /// <param name="stopAt">Only to find out which row is the last one for this rule: the row ends there.</param>
    private ResultRow? Run(SourceRow row, RuleMemory memory, RunReport? report, RulePlan? stopAt)
    {
        var problems = new List<RowProblem>();
        memory.Next();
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
        if (Pass(_rowRules, cells, _styles, []) is { } early)
        {
            return LeaveOut(early, []);
        }

        var values = new Value[_fields.Length];
        var styles = new ColumnStyle[_fields.Length];
        for (var i = 0; i < _fields.Length; i++)
        {
            var filled = Compute(_fields[i], cells, steps: null);
            (values[i], styles[i]) = (filled.Value, filled.Style);
            foreach (var problem in filled.Problems)
            {
                problems.Add(new RowProblem(Stage.Field, _fields[i].Field.Id, null, problem));
            }
        }

        return Pass(_resultRules, values, styles, Fields) is { } late ? LeaveOut(late, values) : new ResultRow(row with { Cells = cells }, values, problems);

        ResultRow? LeaveOut(RulePlan by, Value[] filled)
        {
            if (report is not null && by.Rule is not DropRepeated)
            {
                memory.Lose(by, report);
            }

            if (report is { HearsOfLeftOut: true })
            {
                report.Leave(new ResultRow(row with { Cells = cells }, filled, problems), new RulePlace(by.Stage, by.Index), memory.StaysInstead);
            }

            return null;
        }

        void Hint(bool applies, ProblemCode code)
        {
            if (applies)
            {
                problems.Add(new RowProblem(Stage.Rows, null, null, new Problem(code)));
            }
        }

        // the rule that leaves the row out
        RulePlan? Pass(List<RulePlan> rules, Value[] from, ColumnStyle[] written, IReadOnlyList<TargetField> behind)
        {
            if (row.TooManyCells)
            {
                return null;
            }

            var run = new RuleRun(row.Number, from, written, behind, problems, memory, report, _zone);
            foreach (var rule in rules)
            {
                if (ReferenceEquals(rule, stopAt))
                {
                    run.Remember(rule);
                    return rule;
                }

                report?.CountReached(rule);
                if (!run.Apply(rule))
                {
                    return rule;
                }
            }

            return null;
        }
    }

    private FieldValue Compute(FieldPlan plan, IReadOnlyList<Value> cells, List<TracedStep>? steps)
    {
        // a field nobody has thought of yet stays empty, unless it must not
        var context = new StepContext(
            plan.Column < 0 ? ColumnStyle.Default : _styles[plan.Column],
            _zone,
            name => _table.IndexOf(name) is var place and >= 0 ? (cells[place], _styles[place]) : null)
        {
            Alone = true,
            DayOnly = plan.Field.Type == FieldType.Date,
            NumberWanted = plan.WantsNumber,
        };
        Outcome value = plan.Column < 0 ? Value.Empty : cells[plan.Column];
        foreach (var step in plan.Shared)
        {
            foreach (var inner in step.Steps)
            {
                value = value.Problem is null && !value.Value.IsBlank ? inner.Run(value.Value, context) : value;
            }

            steps?.Add(new TracedStep(step.Shown, Shared: true, value));
        }

        context.Alone = false;
        foreach (var step in plan.Own)
        {
            foreach (var inner in step.Steps)
            {
                value = value.Problem is null ? inner.Run(value.Value, context) : value;
            }

            steps?.Add(new TracedStep(step.Shown, Shared: false, value));
        }

        return value.Problem is null ? FieldConverter.Convert(plan.Field, value.Value, context) : new FieldValue(value.Value, [value.Problem], context.Written);
    }

    private sealed record StepPlan(Step Shown, IReadOnlyList<Step> Steps);

    /// <param name="Column">Minus one when no column belongs to the field.</param>
    /// <param name="Sources">The columns the value comes from: its own, and those that stand in for it when it is empty.</param>
    /// <param name="Used">These, and the ones that are only put behind the value.</param>
    private sealed record FieldPlan(TargetField Field, int Column, IReadOnlyList<StepPlan> Shared, IReadOnlyList<StepPlan> Own, IReadOnlyList<int> Sources, IReadOnlyList<int> Used)
    {
        public bool WantsNumber => Field.Type is FieldType.WholeNumber or FieldType.Number or FieldType.Money;

        /// <summary>The column itself has to hold whole numbers. When a step calculates, 1.250 kg may become 1250 g.</summary>
        public bool WantsWhole => Field.Type == FieldType.WholeNumber && !Shared.Concat(Own).SelectMany(step => step.Steps).Any(step => step is NumberStep);
    }
}
