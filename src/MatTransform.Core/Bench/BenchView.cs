using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>Everything the page of the workbench shows for one place, in values and codes. The page makes the sentences.</summary>
/// <param name="FileName">Nothing when the delivery is gone.</param>
/// <param name="Rules">All saved rules by their key, for the steps that use one.</param>
/// <param name="Columns">Nothing while the file is still being opened.</param>
/// <param name="Failure">Why the file cannot be read the way it is set.</param>
public sealed record BenchView(BenchDraft Draft, BenchPlace Place, IReadOnlyDictionary<string, RuleName> Rules, BenchCount Count, DeliveryReason? Failure, IReadOnlyList<FieldMark> Marks, IReadOnlyList<BenchColumn> Columns,
    ReadingPart? Reading = null, FieldPart? Field = null, SharedPart? Shared = null, OutputPart? Output = null)
{
    public ProfileContent Content => Draft.Content;

    /// <summary>What a rule for whole rows does, also a saved one that nobody uses yet. Nothing when it is gone.</summary>
    public RowRule? Meant(RowRule rule) => RuleName.Meant(Rules, rule);

    /// <summary>How many fields have a column or a value of their own.</summary>
    public int Filled => Marks.Count(mark => mark.IsFilled);

    /// <summary>Fields of the profile that the target does not have any more.</summary>
    public IReadOnlyList<GoneField> Gone { get; init; } = [];

    /// <summary>The rules of the station, where some are worked on.</summary>
    public RulesPart? RowRules { get; init; }

    /// <summary>What the file is calculated with. It knows what a rule means and what its fields are called.</summary>
    public required RunInput Input { get; init; }

    /// <summary>Rules for the rows and for the result that cannot run.</summary>
    public IReadOnlyList<RuleLack> Lacks { get; init; } = [];

    /// <summary>Sheets or lists of the file that are not read; nothing when everything is.</summary>
    public OtherLists? Others { get; init; }

    /// <summary>The columns that no field uses, the empty ones at the end.</summary>
    public IReadOnlyList<BenchColumn> Free
    {
        get
        {
            var steps = Content.Profile.Fields.SelectMany(mapping => mapping.Steps).Select(step => step switch { WhenEmptyColumn other => other.Column, AppendColumn append => append.Column, _ => null });
            var used = Marks.Select(mark => mark.Column).Concat(steps).Concat(Content.Profile.RowRules.SelectMany(rule => rule.Names())).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [.. Columns.Where(column => !used.Contains(column.Name)).OrderBy(column => column.Samples.Count == 0)];
        }
    }

    /// <summary>Most columns are not there: the file is read in a wrong way, and no field can do anything about that.</summary>
    public bool IsReadWrong => IsOpen && Marks.Count(mark => mark.IsColumnGone) is > 1 and var gone && gone * 2 >= Marks.Count(mark => mark.Column is not null);

    public int Wrong => Marks.Count(mark => mark.Status == FieldStatus.Error);

    /// <summary>The numbers for the profile as it is now are still to come.</summary>
    public bool IsCounting => Failure is null && !Count.IsExact;

    /// <summary>The file is open, and there is something to look at.</summary>
    public bool IsOpen => Failure is null && Count.IsOpen;
}

/// <param name="TargetId">The target it belongs to, for a rule of the result.</param>
/// <param name="Row">What a rule for whole rows does.</param>
/// <param name="Id">The number in its address.</param>
public sealed record RuleName(string Name, RuleStage Stage, long? TargetId = null, RowRule? Row = null, long Id = 0)
{
    /// <summary>Whether a profile of this target can use it there.</summary>
    public bool IsFor(RuleStage stage, long target) => Stage == stage && (TargetId is null || TargetId == target);

    /// <summary>What a rule for whole rows does: a saved one stands for another. Nothing when that is gone.</summary>
    public static RowRule? Meant(IReadOnlyDictionary<string, RuleName> all, RowRule rule) => rule is SavedRowRule saved ? all.GetValueOrDefault(saved.Name)?.Row : rule;
}

/// <summary>What is being worked on.</summary>
/// <param name="Name">The supplier.</param>
/// <param name="TargetId">The number of the target.</param>
/// <param name="Saved">Nothing for a new supplier.</param>
public sealed record BenchDraft(long Id, int Revision, string Name, ProfileContent Content, long TargetId, long? Delivery, string? FileName, BenchSaved? Saved = null);

/// <summary>How a draft stands to the profile that new lists are calculated with.</summary>
/// <param name="Profile">The number of the profile.</param>
/// <param name="Began">The number of the version it began with.</param>
/// <param name="Current">The number of the version that holds now.</param>
/// <param name="By">Who has saved that one.</param>
/// <param name="Changes">How many parts are different from the one it began with.</param>
/// <param name="IsSame">Somebody else has saved the very same changes, so there is nothing left to save.</param>
public sealed record BenchSaved(long Profile, int Began, int Current, string By, int Changes, bool IsSame = false)
{
    /// <summary>Somebody else has saved in the meantime, and saving now would undo it.</summary>
    public bool IsOvertaken => Current != Began && Changes > 0;
}

/// <summary>How far the counting is.</summary>
/// <param name="Key">Names what is counted. Another profile has another one.</param>
/// <param name="IsOpen">The file could be opened.</param>
/// <param name="IsExact">The numbers belong to the profile as it is now. Otherwise they are those of the last one, or there are none.</param>
/// <param name="Done">Rows that were looked at so far.</param>
/// <param name="Rows">All rows of the file.</param>
public sealed record BenchCount(string Key, bool IsOpen, bool IsExact, int Done, int? Rows, Tally? Tally);

public enum FieldStatus
{
    /// <summary>Nothing fills the field, and nothing has to.</summary>
    Empty,
    Good,
    Hint,
    Error,
}

/// <summary>A field in the list.</summary>
/// <param name="Column">The column it comes from.</param>
/// <param name="IsColumnGone">The file has no such column.</param>
public sealed record FieldMark(FieldRow Row, FieldStatus Status, bool IsFilled, string? Column, bool IsColumnGone)
{
    public string Key => Row.Field.Id;
}

/// <param name="Samples">The first different values in it.</param>
public sealed record BenchColumn(string Name, IReadOnlyList<FoundSample> Samples);

/// <summary>How the file is read.</summary>
/// <param name="Used">What holds now, whether somebody has set it or not.</param>
/// <param name="Recognised">What the file says about itself; nothing when nobody has looked yet.</param>
/// <param name="Lists">The sheets or lists to choose from, with their number of rows where it is known.</param>
/// <param name="Table">The first rows as they stand in the file.</param>
/// <param name="Unsure">How numbers or dates are written cannot be told from the file.</param>
public sealed record ReadingPart(ReadOptions Used, ReadOptions? Recognised, IReadOnlyList<SourceList> Lists, RawTable? Table, int DamagedCharacters, IReadOnlyList<ProblemCode> Unsure);

/// <param name="Columns">The places of the cells that are shown, with the name of their column when they have one.</param>
/// <param name="More">Columns that are left out.</param>
public sealed record RawTable(IReadOnlyList<RawColumn> Columns, IReadOnlyList<SourceRow> Rows, int HeaderRow, int More);

/// <param name="Place">Where its values stand in a row.</param>
/// <param name="IsUsed">A field takes its value from it.</param>
public sealed record RawColumn(int Place, string? Name, bool IsUsed);

/// <summary>One field with its values.</summary>
/// <param name="Next">The field to go on with; nothing when nothing is left to look at.</param>
/// <param name="Reason">Why the column was proposed, as long as it is the proposed one.</param>
/// <param name="Findings">What is wrong, each with what helps.</param>
/// <param name="Title">The column that says which article a row is.</param>
/// <param name="Picked">The row whose value is explained.</param>
public sealed record FieldPart(FieldMark Mark, FieldMapping Mapping, Suggestion? Reason, IReadOnlyList<AdvisedFinding> Findings, IReadOnlyList<Chip> Chips, int MoreShapes, string? Title, IReadOnlyList<ExampleRow> Rows, ValuePath? Path, FieldRow? Next)
{
    public ExampleRow? Picked { get; init; }

    /// <summary>What the field needs: it is for the currency, it is empty, and all prices of the file have this one.</summary>
    public string? Currency { get; init; }

    /// <summary>The column seems to have its value only in the first row of each group, and nothing fills the empty cells below it.</summary>
    public bool IsGrouped { get; init; }
}

public sealed record AdvisedFinding(CountedFinding Finding, IReadOnlyList<Advice> Advice)
{
    /// <summary>It only happens in headings between the articles, which are to stay out.</summary>
    public bool IsHeading => Finding.Headings > 0 && Finding.Headings == Finding.Rows;
}

/// <summary>Where the way out is.</summary>
public enum AdvicePlace
{
    /// <summary>In a step of the field.</summary>
    Step,
    Reading,

    /// <summary>At the field in the target.</summary>
    Target,
}

/// <summary>What helps with a finding.</summary>
/// <param name="Step">The step, filled in as far as possible.</param>
/// <param name="At">The key of the step that it takes the place of; nothing for a new one.</param>
public sealed record Advice(AdvicePlace Place, Step? Step = null, string? At = null)
{
    /// <summary>More steps that are needed with it.</summary>
    public IReadOnlyList<Step> More { get; init; } = [];

    /// <summary>A rule that leaves the rows out, in place of a step.</summary>
    public RowRule? Rule { get; init; }

    /// <summary>The list in which that rule belongs.</summary>
    public RuleStage Stage { get; init; } = RuleStage.Rows;

    /// <summary>It was tried with some rows, and the finding is gone with it: one click is enough, see <see cref="SolutionCheck"/>. Otherwise the person still has to say something.</summary>
    public bool Solves { get; init; }

    /// <summary>What the value means then, when that is the question.</summary>
    public Value? Meaning { get; init; }

    /// <summary>Names it on the page.</summary>
    public string Id => Rule is not null ? EngineJson.HashOf(Rule) : Step is null ? Place.ToString() : EngineJson.HashOf(More.Prepend(Step));

    /// <summary>The profile with it.</summary>
    /// <param name="meant">What a saved rule stands for.</param>
    /// <exception cref="ConflictException">The step that it changes is gone.</exception>
    public ProfileContent Apply(ProfileContent content, string field, Func<RowRule, RowRule?> meant)
    {
        if (Rule is not null)
        {
            return RuleEdit.Add(content, Stage, Rule, out _, meant);
        }

        var after = At is null ? ProfileEdit.AddStep(content, field, Step!, out _) : ProfileEdit.ChangeStep(content, field, At, Step!, out _);
        return More.Aggregate(after, (so, step) => ProfileEdit.AddStep(so, field, step, out _));
    }
}

/// <summary>A spelling with its number of rows.</summary>
/// <param name="First">The value it is shown with.</param>
/// <param name="IsBad">A row with it has an error.</param>
/// <param name="IsChosen">Only its rows are shown.</param>
public sealed record Chip(string Id, SpellingKind Kind, int Digits, Value First, int Rows, bool IsBad, bool IsChosen);

/// <param name="Title">Which article it is.</param>
/// <param name="After">What goes out, or what is wrong with it.</param>
public sealed record ExampleRow(int Number, Value Title, Value Before, Outcome After);

/// <summary>How the value of one row comes about.</summary>
/// <param name="Start">The cell; nothing without a column.</param>
/// <param name="Shared">The steps that all fields share.</param>
/// <param name="Own">The steps of the field.</param>
public sealed record ValuePath(Value? Start, IReadOnlyList<PathStep> Shared, IReadOnlyList<PathStep> Own, Outcome Result);

/// <param name="Key">Names it among the steps of the field, see <see cref="StepKeys"/>. A shared one has its id.</param>
/// <param name="IsOffHere">The shared step is switched off for this field only.</param>
/// <param name="After">The value behind it. Nothing when it does not run, or when an error came before.</param>
public sealed record PathStep(Step Step, string Key, bool IsOffHere, Outcome? After);

/// <summary>What the shared steps change.</summary>
/// <param name="Lines">The fields they reach.</param>
public sealed record SharedPart(IReadOnlyList<SharedLine> Lines, FieldRow? Next);

/// <param name="Change">Nothing as long as nobody has looked.</param>
public sealed record SharedLine(FieldRow Field, SharedTally? Change);
