using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Bench;

/// <summary>What keeps a solution from being one. The names have a sentence each, <c>Solve.Fault.&lt;name&gt;</c>.</summary>
public enum SolutionFault
{
    /// <summary>Other rows would be left out too.</summary>
    OthersLeftOut,

    /// <summary>Other rows would get another value.</summary>
    OthersChanged,

    /// <summary>Rows would have an error that they do not have now.</summary>
    OthersWrong,

    /// <summary>Some of the rows would keep what was found.</summary>
    NotSolved,

    /// <summary>The rows could not be looked at.</summary>
    NotCounted,
}

/// <summary>What was found out about a solution.</summary>
/// <param name="Rows">The rows that it solves, or with a fault those that speak against it.</param>
public sealed record SolutionResult(int Rows, SolutionFault? Fault = null);

/// <summary>
/// Compares the rows before and after a solution. A button names the rows of one finding, so no other row may vanish, change or go wrong with it. The few rows of a first look and all rows of
/// the file are judged by the same rules.
/// </summary>
public sealed class SolutionCheck
{
    private readonly CountedFinding _finding;
    private readonly IReadOnlyList<TargetField> _fields;
    private readonly int _place;
    private readonly bool _leavesOut;
    private readonly Dictionary<SolutionFault, int> _faults = [];
    private int _found;

    /// <param name="finding">The one to be solved. It belongs to a field.</param>
    /// <param name="leavesOut">The solution is a rule that leaves the rows out, and not a step.</param>
    public SolutionCheck(IReadOnlyList<TargetField> fields, CountedFinding finding, bool leavesOut)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(finding);
        (_fields, _finding, _leavesOut) = (fields, finding, leavesOut);
        _place = fields.Index().First(one => one.Item.Id == finding.Field).Index;
    }

    /// <summary>What the first of the rows has in the field now.</summary>
    public Value? Meaning { get; private set; }

    /// <summary>The worst that speaks against it comes first.</summary>
    public SolutionResult Result => _faults.Count > 0 ? new SolutionResult(_faults.MinBy(fault => fault.Key).Value, _faults.Keys.Min())
        : _found == 0 ? new SolutionResult(0, SolutionFault.NotSolved)
        : new SolutionResult(_found);

    /// <summary>Whether the row has what was found.</summary>
    public bool Has(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return _finding.IsWithoutPrice ? !row.HeldBack && row.Values[_place].IsBlank
            : row.Problems.Any(one => one.Stage == Stage.Field && one.FieldId == _finding.Field && one.Problem.Code == _finding.Code && one.Problem.Blocks == _finding.Blocks);
    }

    /// <summary>Takes the same row of both runs. Null for one that is left out.</summary>
    public void Add(ResultRow? before, ResultRow? after)
    {
        if (before is not null && Has(before))
        {
            _found++;
            Meaning ??= after?.Values[_place];
        }

        if (FaultOf(before, after) is { } fault)
        {
            _faults[fault] = _faults.GetValueOrDefault(fault) + 1;
        }
    }

    private SolutionFault? FaultOf(ResultRow? before, ResultRow? after)
    {
        if (before is null)
        {
            return after is { HeldBack: true } ? SolutionFault.OthersWrong : null; // a rule that compares rows may let another one of several pass
        }

        if (Has(before))
        {
            return after is null ? (_leavesOut ? null : SolutionFault.OthersLeftOut)
                : _leavesOut || Has(after) ? SolutionFault.NotSolved
                : HasNewError(before, after) ? SolutionFault.OthersWrong
                : null;
        }

        return after is null ? SolutionFault.OthersLeftOut
            : HasNewError(before, after) ? SolutionFault.OthersWrong
            : IsChanged(before, after) ? SolutionFault.OthersChanged
            : null;
    }

    private static bool HasNewError(ResultRow before, ResultRow after) =>
        after.HeldBack && after.Problems.Any(now => now.Problem.Blocks && !before.Problems.Any(was => (was.Stage, was.FieldId, was.Problem.Code, was.Problem.Blocks) == (now.Stage, now.FieldId, now.Problem.Code, true)));

    /// <summary>Also a value that was an error and is none any more: nobody has said what it should be. Who tidies up the blanks of a field expects that two of them in a row become one.</summary>
    private bool IsChanged(ResultRow before, ResultRow after)
    {
        for (var i = 0; i < _fields.Count; i++)
        {
            if (before.Values[i] != after.Values[i] && !(i == _place && _finding.Code == ProblemCode.SpacesAround && Words(before.Values[i]).SequenceEqual(Words(after.Values[i]))))
            {
                return true;
            }
        }

        return before.HeldBack && before.Problems.Any(was => was.Problem.Blocks && was.Stage == Stage.Field && !after.Problems.Any(now => now.FieldId == was.FieldId && now.Problem.Blocks));

        static string[] Words(Value value) => value.AsText().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }
}
