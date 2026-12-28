using System.Globalization;
using System.Text.Json.Serialization;
using MatTransform.Core.Backup;
using MatTransform.Engine.Mapping;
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

    /// <summary>The last list went out with a program that did not keep yet what the next one is compared with.</summary>
    BeforeUpdate,

    /// <summary>The profile, its target or a rule does something else than when the last list went out.</summary>
    ChangedSince,

    /// <summary>The very same file has gone out before, and another one since then.</summary>
    EarlierFile,

    /// <summary>Another file with exactly the articles and prices of a list that has gone out before, and another one since then.</summary>
    EarlierPrices,

    /// <summary>Two lists of the supplier came in one import, and nothing says which one is newer.</summary>
    CameTogether,

    /// <summary>The one day that stands in all articles is before the one of the last list.</summary>
    OlderDate,

    /// <summary>The one day that stands in all articles is more than a year away, and the one of the last list was not.</summary>
    FarDate,

    /// <summary>What the profile does was changed by a restore, and nobody has let a list go since.</summary>
    FromBackup,

    /// <summary>No field tells the articles apart, so no list of this supplier can be compared with another one.</summary>
    NothingToTell,

    /// <summary>Most articles of the last list are not in this one.</summary>
    OtherArticles,

    /// <summary>The numbers are those of the last list, but they belong to other articles.</summary>
    OtherNames,

    /// <summary>Known articles are there under another number.</summary>
    NewNumbers,

    /// <summary>A field has another value in most articles, and it is not one that changes every time.</summary>
    ValuesChanged,

    /// <summary>All articles have the same value in a field that had many.</summary>
    OneValue,

    /// <summary>Umlauts were lost before the file was written.</summary>
    BrokenLetters,

    /// <summary>More fields are different than are named.</summary>
    MoreFields,

    /// <summary>One number stands in several rows, more often than last time.</summary>
    Repeated,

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

    /// <summary>A field was empty in nearly all articles, and now it is not.</summary>
    FieldFilled,
    PriceHigher,
    PriceLower,

    /// <summary>The price is many times what it was.</summary>
    PriceTimes,

    /// <summary>Some prices have jumped, the others have not.</summary>
    PricesUneven,

    /// <summary>The prices of a group have all moved by the same step.</summary>
    GroupHigher,
    GroupLower,

    /// <summary>Many prices are far from the old ones, each by another step.</summary>
    PricesApart,

    /// <summary>The new articles cost ten times what the known ones do, or a tenth.</summary>
    NewcomersApart,

    /// <summary>Another currency, or a price for another quantity.</summary>
    UnitChanged,

    /// <summary>Most prices name a currency now, and none did last time.</summary>
    UnitNew,

    /// <summary>The other way round.</summary>
    UnitGone,

    /// <summary>Most articles are new, and all prices together lie higher than those of the last list.</summary>
    AverageHigher,
    AverageLower,
}

/// <param name="Values">What goes into the places of the sentence.</param>
public sealed record CheckReason(CheckCode Code, params IReadOnlyList<string> Values)
{
    /// <summary>An article that shows it; nothing when none does.</summary>
    public ArticleExample? Example { get; init; }

    private const int MostNames = 4;
    private const int MostSigns = 12;

    /// <summary>What does not block, the gravest first. Why it was calculated at all comes last.</summary>
    private static readonly CheckCode[] ByWeight =
    [
        CheckCode.OtherArticles, CheckCode.OtherNames, CheckCode.EarlierFile, CheckCode.EarlierPrices, CheckCode.OlderDate, CheckCode.FarDate, CheckCode.CameTogether, CheckCode.NewNumbers, CheckCode.UnitChanged, CheckCode.UnitNew, CheckCode.UnitGone, CheckCode.PriceTimes, CheckCode.PricesUneven, CheckCode.PriceHigher, CheckCode.PriceLower,
        CheckCode.GroupHigher, CheckCode.GroupLower, CheckCode.PricesApart, CheckCode.NewcomersApart, CheckCode.AverageHigher, CheckCode.AverageLower, CheckCode.FieldMissing, CheckCode.FieldFilled,
        CheckCode.OneValue, CheckCode.BrokenLetters, CheckCode.ValuesChanged, CheckCode.MoreFields, CheckCode.Repeated, CheckCode.FewerRows, CheckCode.MoreRows, CheckCode.NewFinding,
        CheckCode.MoreFound, CheckCode.MoreHeldBack, CheckCode.NewReport, CheckCode.MoreReports, CheckCode.NothingToTell, CheckCode.FieldsGone, CheckCode.OtherLists, CheckCode.DamagedCharacters,
        CheckCode.ReplacedCharacters, CheckCode.FromBackup, CheckCode.ChangedSince, CheckCode.FirstTime, CheckCode.BeforeUpdate, CheckCode.NothingToCompare, CheckCode.AlwaysAsk, CheckCode.ChosenByHand, CheckCode.AnsweredByOther,
        CheckCode.KnownLists, CheckCode.Recalculated, CheckCode.Changed, CheckCode.NewVersion,
    ];

    /// <summary>The smaller, the more somebody has to know it. What blocks comes before everything else.</summary>
    [JsonIgnore]
    public int Rank => Array.IndexOf(ByWeight, Code);

    /// <summary>Nothing can go out before it is solved.</summary>
    public bool Blocks => Code is CheckCode.ListMissing or CheckCode.HeaderMissing or CheckCode.Unreadable or CheckCode.ColumnsMissing or CheckCode.RulesMissing or CheckCode.RuleFieldsGone or CheckCode.RuleIdle
        or CheckCode.NoOutput or CheckCode.OutputBroken or CheckCode.NoRowGood or CheckCode.NoRowLeft;

    /// <summary>Somebody should know it before the files go out. It stops nothing.</summary>
    public bool IsHint => Code is CheckCode.FieldsGone or CheckCode.OtherLists or CheckCode.DamagedCharacters or CheckCode.ReplacedCharacters;

    /// <summary>Why the result is another one than the person has seen.</summary>
    public bool IsNews => Code is CheckCode.Changed or CheckCode.NewVersion or CheckCode.Recalculated;

    /// <summary>It says something about the way, and nothing against the list.</summary>
    public bool IsFormal => IsNews || Code is CheckCode.FromBackup or CheckCode.AlwaysAsk or CheckCode.FirstTime or CheckCode.ChosenByHand or CheckCode.AnsweredByOther or CheckCode.NothingToCompare or CheckCode.BeforeUpdate or CheckCode.KnownLists;

    /// <summary>The list differs from the last one of the supplier.</summary>
    public bool IsOdd => !Blocks && !IsHint && !IsFormal;

    /// <summary>It is about the prices of a field.</summary>
    [JsonIgnore]
    public bool IsPrice => Code is CheckCode.UnitChanged or CheckCode.UnitNew or CheckCode.UnitGone or CheckCode.PriceTimes or CheckCode.PricesUneven or CheckCode.PriceHigher or CheckCode.PriceLower or CheckCode.GroupHigher
        or CheckCode.GroupLower or CheckCode.PricesApart or CheckCode.NewcomersApart or CheckCode.AverageHigher or CheckCode.AverageLower;

    /// <summary>The name of the field that it is about; nothing when it is about the list.</summary>
    [JsonIgnore]
    public string? Field => IsPrice || Code is CheckCode.FieldMissing or CheckCode.FieldFilled or CheckCode.OlderDate or CheckCode.FarDate or CheckCode.OneValue or CheckCode.BrokenLetters or CheckCode.ValuesChanged ? Values[0] : null;

    /// <summary>The last list had the same hint, and it has gone out. Whoever let it go knows it.</summary>
    public bool IsKnownFrom(IReadOnlyList<CheckReason> last)
    {
        ArgumentNullException.ThrowIfNull(last);
        return Code == CheckCode.KnownLists || (IsHint && last.FirstOrDefault(reason => reason.Code == Code) is { } before && Code switch
        {
            CheckCode.DamagedCharacters => Number(0) <= RunCompare.Tolerated((int)before.Number(0)),
            CheckCode.ReplacedCharacters => Values[0].EnumerateRunes().All(sign => before.Values[0].EnumerateRunes().Contains(sign)),
            CheckCode.OtherLists => Values.Skip(1).All(before.Values.Skip(1).Contains), // the sheet that is read may be called after the month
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

    public string Text(string language) => Example is null ? Sentence(language) : Sentence(language).TrimEnd('.') + Example.Text(language) + ".";

    private string Sentence(string language) => Code switch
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
        CheckCode.PricesUneven or CheckCode.PricesApart or CheckCode.ValuesChanged or CheckCode.AverageHigher or CheckCode.AverageLower => TextCatalog.Get(language, "Check." + Code, Values[0], Count(language, 1), Count(language, 2)),
        CheckCode.GroupHigher or CheckCode.GroupLower or CheckCode.FieldFilled => TextCatalog.Get(language, "Check." + Code, Values[0], Count(language, 1), Count(language, 2), Count(language, 3)),
        CheckCode.NewcomersApart => TextCatalog.Get(language, "Check.NewcomersApart", Values[0], Price(language, 1), Price(language, 2)),
        CheckCode.OneValue => TextCatalog.Get(language, "Check.OneValue", Values[0], Count(language, 1), Values[3] == nameof(FieldType.Number) ? decimal.Parse(Values[2], CultureInfo.InvariantCulture).ToString(CultureInfo.GetCultureInfo(language)) : Values[2]),
        CheckCode.BrokenLetters => TextCatalog.Get(language, Values[1] == "1" ? "Check.BrokenLetters.One" : "Check.BrokenLetters", Values[0], Count(language, 1), Values[2]),
        CheckCode.OlderDate => TextCatalog.Get(language, "Check.OlderDate", Values[0], Day(language, 1, isWithYear: true), Day(language, 2, isWithYear: true)),
        CheckCode.FarDate => TextCatalog.Get(language, "Check.FarDate", Values[0], Day(language, 1, isWithYear: true)),
        CheckCode.FromBackup => TextCatalog.Get(language, Values[0] == nameof(BackupKind.Profile) ? "Check.FromBackup.File" : "Check.FromBackup"),
        CheckCode.UnitChanged => TextCatalog.Get(language, Values[1] == "1" ? "Check.UnitChanged.One" : "Check.UnitChanged", Values[0], Count(language, 1), Count(language, 2), Unit(3), Unit(4)),
        CheckCode.UnitNew or CheckCode.UnitGone => TextCatalog.Get(language, "Check." + Code, Values[0], Unit(1)),
        CheckCode.NewNumbers => TextCatalog.Get(language, "Check.NewNumbers", Count(language, 0), Count(language, 1)),
        CheckCode.MoreFields => TextCatalog.Get(language, Values[0] == "1" ? "Check.MoreFields.One" : "Check.MoreFields", Count(language, 0)),
        CheckCode.Repeated => TextCatalog.Get(language, "Check.Repeated", Count(language, 0), Count(language, 1), Count(language, 2)),
        CheckCode.EarlierFile or CheckCode.EarlierPrices => TextCatalog.Get(language, "Check." + Code, Day(language, 0, isWithYear: Values[0][..4] != Values[2][..4])),
        _ => TextCatalog.Get(language, "Check." + Code, [.. Values]),
    };

    /// <summary>The delivery that the sentence speaks of; nothing when it speaks of none.</summary>
    [JsonIgnore]
    public long? Delivery => Code is CheckCode.EarlierFile or CheckCode.EarlierPrices or CheckCode.CameTogether && Values[1].Length > 0 ? Number(1) : null;

    /// <summary>The same sentence when that delivery is gone.</summary>
    public CheckReason WithoutDelivery() => this with { Values = [Values[0], "", .. Values.Skip(2)] };

    /// <param name="code"><see cref="CheckCode.EarlierFile"/> or <see cref="CheckCode.EarlierPrices"/>.</param>
    /// <param name="day">When that list went out, and what day it is, both where the installation is.</param>
    public static CheckReason Earlier(CheckCode code, DateOnly day, long? delivery, DateOnly today) => new(code, Written(day), delivery?.ToString(CultureInfo.InvariantCulture) ?? "", Written(today));

    /// <param name="fileName">The other list of the same import.</param>
    public static CheckReason Together(string fileName, long delivery) => new(CheckCode.CameTogether, fileName, delivery.ToString(CultureInfo.InvariantCulture));

    private static string Written(DateOnly day) => day.ToString("O", CultureInfo.InvariantCulture);

    private string Day(string language, int place, bool isWithYear) =>
        DateOnly.Parse(Values[place], CultureInfo.InvariantCulture).ToString(TextCatalog.Get(language, "Check.Day") + (isWithYear ? " yyyy" : ""), CultureInfo.GetCultureInfo(language));

    private string Price(string language, int place) => decimal.Parse(Values[place], CultureInfo.InvariantCulture).ToString("N2", CultureInfo.GetCultureInfo(language));

    /// <summary>What stands beside a price, as people write it: "EUR", "EUR/100 Stk".</summary>
    private string Unit(int place) => Values[place].ToUpperInvariant().Replace("STK", " Stk", StringComparison.Ordinal).Trim();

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
