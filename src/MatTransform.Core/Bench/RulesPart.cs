using MatTransform.Core.Deliveries;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>The rules for whole rows, those of the file or those of the result, with rows that show what they do.</summary>
/// <param name="Columns">What stands in the cells of the rows, first what the rules speak of.</param>
/// <param name="More">Columns that are left out.</param>
public sealed record RulesPart(RuleStage Stage, IReadOnlyList<RuleItem> Rules, IReadOnlyList<RuleColumn> Columns, int More, IReadOnlyList<RuleRow> Rows);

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
/// <param name="Reported">The rules that have reported it.</param>
public sealed record RuleRow(int Number, RulePlace? Left, IReadOnlyList<int> Reported, IReadOnlyList<RuleCell> Cells);

/// <param name="IsNew">A rule has put the value there.</param>
/// <param name="Problem">What is wrong with it.</param>
public sealed record RuleCell(Value Value, bool IsNew = false, Problem? Problem = null);

/// <summary>What a rule would do, while somebody is still filling in its form.</summary>
/// <param name="Rows">The rows it was tried with.</param>
/// <param name="AreAll">These are all rows of the file, and not only the first.</param>
/// <param name="Hits">The rows that it leaves out, changes or reports.</param>
/// <param name="Unsure">The rows whose value it cannot compare.</param>
/// <param name="Columns">What it looks at.</param>
/// <param name="Lines">The first of the rows that it hits.</param>
/// <param name="Ignored">The rows with an error, for a rule that passes them by.</param>
public sealed record TriedRule(RuleEffect Effect, int Rows, bool AreAll, int Hits, int Unsure, IReadOnlyList<RuleColumn> Columns, IReadOnlyList<TriedRow> Lines, int Ignored = 0);

/// <param name="Title">Which article it is.</param>
/// <param name="After">What the rule makes of the cells; nothing when it changes none.</param>
public sealed record TriedRow(int Number, Value Title, IReadOnlyList<Value> Before, IReadOnlyList<Value>? After);
