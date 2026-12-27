using MatTransform.Core.Deliveries;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>The rules for whole rows, those of the file or those of the result, with rows that show what they do.</summary>
/// <param name="Show">Which rows are shown.</param>
/// <param name="Counts">What else can be shown, with the number of rows; nothing as long as nobody has counted, and when there is only one kind.</param>
/// <param name="Columns">What stands in the cells of the rows: first the number and the name of the article, then what the rules speak of.</param>
/// <param name="More">Columns that are left out.</param>
/// <param name="Rows">In the order of the file.</param>
public sealed record RulesPart(RuleStage Stage, IReadOnlyList<RuleItem> Rules, RowShow Show, IReadOnlyList<RowsOf> Counts, IReadOnlyList<RuleColumn> Columns, int More, IReadOnlyList<RuleRow> Rows)
{
    /// <summary>All columns are shown, and there are more than the few at the beginning.</summary>
    public bool IsWide { get; init; }
}

/// <summary>Which rows somebody wants to see beside the rules.</summary>
public enum RowShow
{
    All,
    Left,
    Notes,
    Errors,
}

/// <param name="Rows">How many there are in the whole file.</param>
public sealed record RowsOf(RowShow Show, int Rows);

/// <summary>A rule in its list.</summary>
/// <param name="Key">Names it, see <see cref="StepKeys"/>.</param>
/// <param name="Meant">What it does: a saved rule stands for another. Nothing when that one is gone.</param>
/// <param name="Tally">What it has done; nothing as long as nobody has counted, or when it does not run.</param>
/// <param name="Lacks">Why it does not run.</param>
/// <param name="Unsure">In how many rows it could not compare the value. They stay as they are.</param>
public sealed record RuleItem(RowRule Rule, string Key, RowRule? Meant, RuleTally? Tally, IReadOnlyList<RuleLack> Lacks, int Unsure);

/// <param name="Name">The column of the file, or the name of the field.</param>
/// <param name="Field">Nothing for the rows of the file.</param>
/// <param name="IsNamed">A rule speaks of it.</param>
public sealed record RuleColumn(string Name, TargetField? Field, bool IsNamed);

/// <summary>A row with what the rules have made of it.</summary>
/// <param name="Left">The rule that has left it out.</param>
/// <param name="IsWrong">It does not go out because of an error.</param>
/// <param name="Notes">What somebody should know about it, what a rule has reported first.</param>
public sealed record RuleRow(int Number, RulePlace? Left, bool IsWrong, IReadOnlyList<RowNote> Notes, IReadOnlyList<RuleCell> Cells);

/// <param name="IsNew">A rule has put the value there.</param>
/// <param name="Problem">What is wrong with it.</param>
public sealed record RuleCell(Value Value, bool IsNew = false, Problem? Problem = null);

/// <summary>What a rule would do, while somebody is still filling in its form.</summary>
/// <param name="Rule">What it does, also for a saved one.</param>
/// <param name="AreAll">It was tried with all rows of the file, and not only with the first.</param>
/// <param name="Unsure">The rows whose value it cannot compare.</param>
/// <param name="Columns">What it looks at. For duplicates also what else is different in the rows.</param>
/// <param name="Lines">The first of the rows that it hits.</param>
public sealed record TriedRule(RowRule Rule, RuleTally Done, bool AreAll, int Unsure, IReadOnlyList<RuleColumn> Columns, IReadOnlyList<TriedRow> Lines)
{
    /// <summary>The column or the field that is not there. Then nothing was tried.</summary>
    public string? Missing { get; init; }

    /// <summary>A price that is compared with others, or one of these, has no value in any row.</summary>
    public RuleColumn? Empty { get; init; }
}

/// <param name="Title">Which article it is.</param>
/// <param name="After">What the rule makes of the cells; nothing when it changes none.</param>
/// <param name="Instead">The row that stays in its place.</param>
public sealed record TriedRow(int Number, Value Title, IReadOnlyList<Value> Before, IReadOnlyList<Value>? After, TriedRow? Instead = null);

/// <summary>A value and in how many rows it stands, for somebody who says what a rule should look for.</summary>
public sealed record RuleValue(Value Value, int Rows);
