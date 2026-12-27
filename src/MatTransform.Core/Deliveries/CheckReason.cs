using System.Globalization;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;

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

    /// <summary>Somebody had it calculated once more.</summary>
    Recalculated,

    /// <summary>MatTransform did not recognise the supplier, a person did.</summary>
    ChosenByHand,

    /// <summary>Somebody has answered a question and may not put anything out any more.</summary>
    AnsweredByOther,

    /// <summary>Files have gone out with this profile, but none of its deliveries is left.</summary>
    NothingToCompare,

    /// <summary>The profile, its target or a rule does something else than when the last list went out.</summary>
    ChangedSince,

    /// <summary>Hardly any article of the last list is in this one.</summary>
    OtherArticles,

    /// <summary>The numbers are those of the last list, but they belong to other articles.</summary>
    OtherNames,

    /// <summary>A kind of error or hint that the last list did not have.</summary>
    NewFinding,
    NewReport,

    /// <summary>The last list had it too, but in far fewer rows.</summary>
    MoreFound,
    MoreReports,
    MoreHeldBack,
    FewerRows,
    MoreRows,

    /// <summary>A field is empty in more articles than last time.</summary>
    FieldMissing,
    PriceHigher,
    PriceLower,

    /// <summary>The price is many times what it was.</summary>
    PriceTimes,

    /// <summary>Some prices have jumped, the others have not.</summary>
    PricesUneven,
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
    public bool IsNews => Code is CheckCode.Changed or CheckCode.NewVersion or CheckCode.Recalculated;

    /// <summary>It says something about the way, and nothing against the list.</summary>
    public bool IsFormal => IsNews || Code is CheckCode.AlwaysAsk or CheckCode.FirstTime or CheckCode.ChosenByHand or CheckCode.AnsweredByOther or CheckCode.NothingToCompare or CheckCode.KnownLists;

    /// <summary>The list differs from the last one of the supplier.</summary>
    public bool IsOdd => !Blocks && !IsHint && !IsFormal;

    /// <summary>The last list had the same hint, and it has gone out. Whoever let it go knows it.</summary>
    public bool IsKnownFrom(IReadOnlyList<CheckReason> last)
    {
        ArgumentNullException.ThrowIfNull(last);
        return Code == CheckCode.KnownLists || (IsHint && last.FirstOrDefault(reason => reason.Code == Code) is { } before && Code switch
        {
            CheckCode.DamagedCharacters => Number(0) <= RunCompare.Tolerated((int)before.Number(0)),
            CheckCode.ReplacedCharacters => Values[0].EnumerateRunes().All(sign => before.Values[0].EnumerateRunes().Contains(sign)),
            _ => Values.All(before.Values.Contains),
        });
    }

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
        CheckCode.DamagedCharacters => TextCatalog.Get(language, "Check.DamagedCharacters", Count(language, 0)),
        CheckCode.OtherArticles => TextCatalog.Get(language, Values[0] == "0" ? "Check.OtherArticles.None" : "Check.OtherArticles", Count(language, 0), Count(language, 1), Values[2]),
        CheckCode.OtherNames => TextCatalog.Get(language, "Check.OtherNames", Count(language, 0), Count(language, 1), Values[2]),
        CheckCode.NewFinding => TextCatalog.Get(language, Values[1] == "1" ? "Check.NewFinding.One" : "Check.NewFinding", Found(language, 2), Count(language, 1)),
        CheckCode.MoreFound => TextCatalog.Get(language, "Check.MoreFound", Found(language, 3), Count(language, 1), Count(language, 2)),
        CheckCode.NewReport => TextCatalog.Get(language, Values[0] == "1" ? "Check.NewReport.One" : "Check.NewReport", Count(language, 0)),
        CheckCode.MoreReports or CheckCode.MoreHeldBack or CheckCode.MoreRows => TextCatalog.Get(language, "Check." + Code, Count(language, 0), Count(language, 1)),
        CheckCode.FewerRows => TextCatalog.Get(language, Values[0] == "1" ? "Check.FewerRows.One" : "Check.FewerRows", Count(language, 0), Count(language, 1)),
        CheckCode.FieldMissing => TextCatalog.Get(language, Values[1] == "1" ? "Check.FieldMissing.One" : "Check.FieldMissing", Values[0], Count(language, 1), Count(language, 2)),
        CheckCode.PriceHigher or CheckCode.PriceLower or CheckCode.PriceTimes => TextCatalog.Get(language, "Check." + Code, Values[0], Count(language, 1)),
        CheckCode.PricesUneven => TextCatalog.Get(language, "Check.PricesUneven", Values[0], Count(language, 1), Count(language, 2)),
        _ => TextCatalog.Get(language, "Check." + Code, [.. Values]),
    };

    private long Number(int place) => long.Parse(Values[place], CultureInfo.InvariantCulture);

    private string Count(string language, int place) => Number(place).ToString("N0", CultureInfo.GetCultureInfo(language));

    /// <summary>"Net price: “on request” is not a number". The parts of the problem begin at this place: the code, the first value and the limit.</summary>
    private string Found(string language, int place) => (Values[0].Length == 0 ? "" : Values[0] + ": ") +
        EngineText.Of(language, new Problem(Enum.Parse<ProblemCode>(Values[place]), Values[place + 1], Values[place + 2].Length == 0 ? null : decimal.Parse(Values[place + 2], CultureInfo.InvariantCulture)));

    /// <summary>A workbook may have a sheet for every month.</summary>
    private static string Names(string language, IReadOnlyList<string> names)
    {
        var named = string.Join(", ", names.Take(MostNames).Select(name => TextCatalog.Get(language, "Check.List", name)));
        return names.Count > MostNames ? TextCatalog.Get(language, "Check.MoreLists", named, names.Count - MostNames) : named;
    }
}
