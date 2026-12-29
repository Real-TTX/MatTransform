using System.Globalization;
using MatTransform.Core.Backup;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Deliveries;

/// <summary>What is known about a delivery after all its rows were calculated.</summary>
/// <param name="Good">Rows that can go out.</param>
/// <param name="MissingColumns">Columns that the profile uses and the file does not have.</param>
/// <param name="MissingRules">The names of saved rules that are gone.</param>
/// <param name="GoneFields">The names of fields that are gone.</param>
/// <param name="Outputs">How many files there are to write.</param>
/// <param name="Broken">Outputs that cannot be written, with what is wrong.</param>
/// <param name="AlwaysAsk">What the profile says.</param>
/// <param name="IsFirst">Nothing has gone out with this profile yet.</param>
public sealed record Examined(int Good, IReadOnlyList<string> MissingColumns, IReadOnlyList<string> MissingRules, IReadOnlyList<string> GoneFields, int DamagedCharacters, int Outputs, IReadOnlyList<BrokenOutput> Broken, bool AlwaysAsk, bool IsFirst)
{
    /// <summary>The names of fields that a rule needs and that are gone.</summary>
    public IReadOnlyList<string> GoneRuleFields { get; init; } = [];

    /// <summary>A rule or a step can do nothing where it stands.</summary>
    public bool IsIdle { get; init; }

    /// <summary>The rules leave out every row.</summary>
    public bool IsAllLeftOut { get; init; }

    /// <summary>What else is in the file; nothing when everything is read.</summary>
    public OtherLists? Lists { get; init; }

    /// <summary>Signs that a file cannot hold.</summary>
    public string Replaced { get; init; } = "";

    /// <summary>What is different from the last list of the supplier, see <see cref="RunCompare"/>.</summary>
    public IReadOnlyList<CheckReason> Odd { get; init; } = [];

    /// <summary>Files have gone out with the profile, but there is none left to compare with.</summary>
    public bool IsAlone { get; init; }

    /// <summary>What was restored since a person has let a list go, see <see cref="SupplierProfile.AskNext"/>.</summary>
    public BackupKind? FromBackup { get; init; }

    /// <summary>There is one, but the program that has calculated it did not keep yet what could be compared.</summary>
    public bool IsBeforeUpdate { get; init; }
}

/// <param name="Name">What the output is called.</param>
public sealed record BrokenOutput(string Name, OutputProblem Problem, string Detail);

/// <summary>Says why a result needs a person, the worst first. What blocks can never go out: a missing column would leave a whole field empty.</summary>
public static class RunJudge
{
    /// <summary>Nobody reads a long list, and the first of them are enough to look closer.</summary>
    private const int MostOdd = 5;

    public static IReadOnlyList<CheckReason> Of(Examined run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var reasons = Blocking(run).ToList();
        if (reasons.Count == 0 && run.Good == 0)
        {
            reasons.Add(new CheckReason(run.IsAllLeftOut ? CheckCode.NoRowLeft : CheckCode.NoRowGood));
        }

        // that something else has changed is what a restore does
        reasons.AddRange(run.Odd.Where(reason => run.FromBackup is null || reason.Code != CheckCode.ChangedSince).OrderBy(reason => reason.Rank).Take(MostOdd));
        if (run.FromBackup is { } kind)
        {
            reasons.Add(new CheckReason(CheckCode.FromBackup, kind.ToString()));
        }

        if (run.GoneFields.Count > 0)
        {
            reasons.Add(new CheckReason(CheckCode.FieldsGone, run.GoneFields));
        }

        if (run.Lists is { } lists)
        {
            reasons.Add(CheckReason.Of(lists));
        }

        if (run.DamagedCharacters > 0)
        {
            reasons.Add(new CheckReason(CheckCode.DamagedCharacters, run.DamagedCharacters.ToString(CultureInfo.InvariantCulture)));
        }

        if (run.Replaced.Length > 0)
        {
            reasons.Add(new CheckReason(CheckCode.ReplacedCharacters, run.Replaced));
        }

        if (run.AlwaysAsk)
        {
            reasons.Add(new CheckReason(CheckCode.AlwaysAsk));
        }

        if (run.IsFirst)
        {
            reasons.Add(new CheckReason(CheckCode.FirstTime));
        }
        else if (run.IsAlone)
        {
            reasons.Add(new CheckReason(run.IsBeforeUpdate ? CheckCode.BeforeUpdate : CheckCode.NothingToCompare));
        }

        return [.. reasons.OrderBy(reason => reason.Rank)];
    }

    /// <summary>
    /// Whether the files may go out although nobody has looked at them. Everything has to speak for it: the supplier was recognised or a question was answered, there is a last list to compare with,
    /// and nothing is said about this one that was not said about that one too.
    /// </summary>
    /// <param name="last">The reasons of the last list that has gone out; nothing when there is none.</param>
    public static bool MayGo(RunOrder order, IReadOnlyList<CheckReason> reasons, IReadOnlyList<CheckReason>? last)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(reasons);
        return order is { Mode: RunMode.Judge, ByItself: true } && last is not null && reasons.All(reason => reason.IsKnownFrom(last));
    }

    /// <summary>What stops the files before a single row was calculated.</summary>
    public static IEnumerable<CheckReason> Blocking(Examined run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.MissingColumns.Count > 0)
        {
            yield return new CheckReason(CheckCode.ColumnsMissing, run.MissingColumns);
        }

        if (run.MissingRules.Count > 0)
        {
            yield return new CheckReason(CheckCode.RulesMissing, run.MissingRules);
        }

        if (run.GoneRuleFields.Count > 0)
        {
            yield return new CheckReason(CheckCode.RuleFieldsGone, run.GoneRuleFields);
        }

        if (run.IsIdle)
        {
            yield return new CheckReason(CheckCode.RuleIdle);
        }

        if (run.Outputs == 0)
        {
            yield return new CheckReason(CheckCode.NoOutput);
        }

        foreach (var output in run.Broken)
        {
            yield return new CheckReason(CheckCode.OutputBroken, output.Name, output.Problem.ToString(), output.Detail);
        }
    }
}
