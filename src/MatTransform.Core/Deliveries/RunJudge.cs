using MatTransform.Engine.Reading;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Deliveries;

/// <summary>Why somebody has to look at a result. The names are stored; each has the sentence <c>Check.&lt;name&gt;</c>.</summary>
public enum CheckCode
{
    /// <summary>Something has changed between looking at the result and putting it out.</summary>
    Changed,

    /// <summary>The same, and it was the profile: somebody has saved a new version.</summary>
    NewVersion,

    /// <summary>The list or the sheet that the profile reads is not in this file.</summary>
    ListMissing,

    /// <summary>The file has fewer rows than the one with the headings.</summary>
    HeaderMissing,

    /// <summary>The file cannot be read the way the profile says, see <see cref="FileTrouble"/>.</summary>
    Unreadable,
    ColumnsMissing,
    RulesMissing,

    /// <summary>A rule for the result speaks of fields that the target does not have any more.</summary>
    RuleFieldsGone,

    /// <summary>A rule or a step can do nothing where it stands.</summary>
    RuleIdle,
    NoOutput,

    /// <summary>An output cannot be written, see <see cref="OutputProblem"/>.</summary>
    OutputBroken,
    NoRowGood,
    FieldsGone,

    /// <summary>The file has other sheets or lists, which nobody reads.</summary>
    OtherLists,

    /// <summary>The same ones as when somebody chose the one that is read.</summary>
    KnownLists,
    DamagedCharacters,

    /// <summary>A file cannot hold these signs and gets others in their place.</summary>
    ReplacedCharacters,
    AlwaysAsk,
    FirstTime,

    /// <summary>The rules of the profile leave out every row, and none of them is wrong.</summary>
    NoRowLeft,
}

/// <param name="Values">What goes into the places of the sentence.</param>
public sealed record CheckReason(CheckCode Code, params IReadOnlyList<string> Values)
{
    private const int MostNames = 4;
    private const int MostSigns = 12;

    /// <summary>Nothing can go out before it is solved.</summary>
    public bool Blocks => Code is CheckCode.ListMissing or CheckCode.HeaderMissing or CheckCode.Unreadable or CheckCode.ColumnsMissing or CheckCode.RulesMissing or CheckCode.RuleFieldsGone or CheckCode.RuleIdle
        or CheckCode.NoOutput or CheckCode.OutputBroken or CheckCode.NoRowGood or CheckCode.NoRowLeft;

    /// <summary>Somebody should know it before the files go out. It stops nothing.</summary>
    public bool IsHint => Code is CheckCode.FieldsGone or CheckCode.OtherLists or CheckCode.DamagedCharacters or CheckCode.ReplacedCharacters;

    /// <summary>Why the result is another one than the person has seen.</summary>
    public bool IsNews => Code is CheckCode.Changed or CheckCode.NewVersion;

    public static CheckReason Of(OtherLists lists)
    {
        ArgumentNullException.ThrowIfNull(lists);
        return new(lists.IsKnown ? CheckCode.KnownLists : CheckCode.OtherLists, [lists.Read, .. lists.Left]);
    }

    /// <summary>The file cannot be read with the settings of the profile.</summary>
    public static CheckReason Of(ReadException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Problem switch
        {
            ReadProblem.ListMissing => new(CheckCode.ListMissing, error.Detail ?? ""),
            ReadProblem.HeaderRowMissing => new(CheckCode.HeaderMissing),
            _ => Of(DeliveryReason.Of(error)),
        };
    }

    public static CheckReason Of(DeliveryReason reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new(CheckCode.Unreadable, [reason.Trouble.ToString(), .. reason.Values]);
    }

    public string Text(string language) => Code switch
    {
        CheckCode.Unreadable => new DeliveryReason(Enum.Parse<FileTrouble>(Values[0]), [.. Values.Skip(1)]).Heading(language) + ".",
        CheckCode.OutputBroken => TextCatalog.Get(language, "Check.OutputBroken", Values[0], TextCatalog.Get(language, "OutputProblem." + Values[1], Values[2])),
        CheckCode.ColumnsMissing or CheckCode.RulesMissing or CheckCode.RuleFieldsGone or CheckCode.FieldsGone => TextCatalog.Get(language, $"Check.{Code}{(Values.Count == 1 ? ".One" : "")}", string.Join(", ", Values)),
        CheckCode.OtherLists or CheckCode.KnownLists => TextCatalog.Get(language, "Check." + Code, Values[0], Names(language, [.. Values.Skip(1)])),
        CheckCode.ReplacedCharacters => TextCatalog.Get(language, "Check.ReplacedCharacters", string.Join(" ", Values[0].EnumerateRunes().Take(MostSigns))),
        _ => TextCatalog.Get(language, "Check." + Code, [.. Values]),
    };

    /// <summary>A workbook may have a sheet for every month.</summary>
    private static string Names(string language, IReadOnlyList<string> names)
    {
        var named = string.Join(", ", names.Take(MostNames).Select(name => TextCatalog.Get(language, "Check.List", name)));
        return names.Count > MostNames ? TextCatalog.Get(language, "Check.MoreLists", named, names.Count - MostNames) : named;
    }
}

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
}

/// <param name="Name">What the output is called.</param>
public sealed record BrokenOutput(string Name, OutputProblem Problem, string Detail);

/// <summary>Says why a result needs a person, the worst first. What blocks can never go out: a missing column would leave a whole field empty.</summary>
public static class RunJudge
{
    public static IReadOnlyList<CheckReason> Of(Examined run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var reasons = Blocking(run).ToList();
        if (reasons.Count == 0 && run.Good == 0)
        {
            reasons.Add(new CheckReason(run.IsAllLeftOut ? CheckCode.NoRowLeft : CheckCode.NoRowGood));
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
            reasons.Add(new CheckReason(CheckCode.DamagedCharacters, run.DamagedCharacters.ToString(System.Globalization.CultureInfo.InvariantCulture)));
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

        return reasons;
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
