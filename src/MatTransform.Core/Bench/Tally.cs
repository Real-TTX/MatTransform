using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>What one pass over all rows has found out. It answers every question of the workbench until the profile changes.</summary>
/// <param name="Columns">How the values of each mapped column are written, by the name of the column.</param>
/// <param name="Shared">What the shared steps change, by the field.</param>
public sealed record Tally(int Read, int Good, int HeldBack, int Dropped, IReadOnlyList<CountedFinding> Findings, IReadOnlyDictionary<string, ColumnTally> Columns, IReadOnlyDictionary<string, SharedTally> Shared)
{
    /// <summary>The first articles without an error.</summary>
    public IReadOnlyList<ResultRow> First { get; init; } = [];

    /// <summary>What each rule for rows has done. A rule to which no row came is not among them.</summary>
    public IReadOnlyList<RuleTally> Rules { get; init; } = [];

    /// <summary>Rows that a rule has left out, with the rule: all of the first look, and the first ones of every rule.</summary>
    public IReadOnlyDictionary<int, RulePlace> Left { get; init; } = new Dictionary<int, RulePlace>();

    /// <summary>Rows that a rule for the rows of the file has reported, and left where they are.</summary>
    public int Reported { get; init; }

    /// <summary>Rows that go out and that somebody should know something about.</summary>
    public int Noted { get; init; }

    /// <summary>See <see cref="GoodRows.Signs"/>.</summary>
    public IReadOnlyDictionary<string, string> Signs { get; init; } = new Dictionary<string, string>();

    public TimeSpan Took { get; init; }

    /// <summary>The rules leave out every row.</summary>
    public bool TakesAll => Read > 0 && Dropped == Read;

    /// <summary>How many rows the rules of a stage have left out.</summary>
    public int DroppedBy(Stage stage) => Rules.Where(rule => rule.Stage == stage).Sum(rule => rule.Dropped);

    public RuleTally? Of(RulePlace rule) => Rules.FirstOrDefault(one => one.Stage == rule.Stage && one.Rule == rule.Rule);
}

/// <summary>What one rule for rows has done.</summary>
/// <param name="Rule">Its place in the list of the profile.</param>
/// <param name="Rows">The rows it has left out, changed or reported.</param>
/// <param name="Dropped">Those that it has left out.</param>
/// <param name="FirstRows">The numbers of the first of them.</param>
/// <param name="Reached">The rows that came to it.</param>
/// <param name="Ignored">The rows with an error that a rule against duplicates has not compared.</param>
/// <param name="Lost">The articles that are gone altogether, see <see cref="RuleCount.Lost"/>.</param>
public sealed record RuleTally(Stage Stage, int Rule, int Rows, int Dropped, IReadOnlyList<int> FirstRows, int Reached = 0, int Ignored = 0, int Lost = 0)
{
    /// <summary>No row is left behind it.</summary>
    public bool TakesAll => Dropped > 0 && Dropped == Reached;
}

/// <summary>One cause with the values it comes from.</summary>
/// <param name="Limit">The limit that was broken.</param>
/// <param name="Values">Different values with their number of rows, the most frequent first. Not more than the first few kinds.</param>
/// <param name="HasMore">There are other values too.</param>
/// <param name="FirstRows">The numbers of the first rows.</param>
/// <param name="Rule">The place of the rule that has found it.</param>
/// <param name="Headings">Of the rows without a value, those that look like a heading between the articles.</param>
public sealed record CountedFinding(Stage Stage, ProblemCode Code, bool Blocks, int Rows, IReadOnlyList<CountedValue> Values, bool HasMore, IReadOnlyList<int> FirstRows, string? Field = null, decimal? Limit = null, int? Rule = null, int Headings = 0)
{
    /// <summary>Nothing when no rule has found it.</summary>
    public RulePlace? By() => Rule is { } rule ? new RulePlace(Stage, rule) : null;

    /// <summary>The articles go out, but without this price. A field that has to be filled gives an error instead.</summary>
    public bool IsWithoutPrice => Code == ProblemCode.Missing && !Blocks;

    /// <summary>Blanks around a text. Nothing is lost by them, so no list waits for that.</summary>
    public bool IsHarmless => Code == ProblemCode.SpacesAround;

    /// <summary>In the order in which somebody should read them.</summary>
    public static IEnumerable<CountedFinding> Sorted(IEnumerable<CountedFinding> findings) =>
        findings.OrderByDescending(finding => finding.Blocks).ThenBy(finding => finding.IsHarmless).ThenByDescending(finding => finding.Rows);
}

/// <summary>A value of the file and in how many rows it stands.</summary>
public sealed record CountedValue(string Text, int Rows);

/// <summary>The spellings of a column.</summary>
/// <param name="Values">The values themselves, when there are only a few.</param>
/// <param name="Shapes">The spellings, the most frequent first.</param>
/// <param name="Others">How many spellings are not in the list.</param>
/// <param name="OtherPatterns">In how many rows one of these is a <see cref="SpellingKind.Pattern"/>.</param>
public sealed record ColumnTally(IReadOnlyList<SpellingCount>? Values, IReadOnlyList<SpellingCount> Shapes, int Others, int OtherPatterns);

/// <param name="Spelling">See <see cref="Bench.Spelling"/>.</param>
/// <param name="First">The first value that is written like this.</param>
/// <param name="FirstRows">The numbers of the first rows.</param>
/// <param name="BadFor">The fields that have an error with a value like this.</param>
public sealed record SpellingCount(string Spelling, int Rows, Value First, IReadOnlyList<int> FirstRows, IReadOnlySet<string> BadFor);

/// <summary>What the shared steps do to a field.</summary>
/// <param name="Rows">In how many rows they change the value.</param>
/// <param name="Before">The first value that they change.</param>
public sealed record SharedTally(int Rows, Value Before, Outcome After);
