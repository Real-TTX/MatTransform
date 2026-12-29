using System.Reflection;
using System.Text.Json.Serialization;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;

namespace MatTransform.Tests.Support;

/// <summary>Every kind of a step, a rule and a format, with everything that can be set and with nothing that can be left out.</summary>
internal static class Examples
{
    public static IReadOnlyList<Step> Steps { get; } =
    [
        new TidySpaces(), new TidySpaces { Off = true }, new RemoveText("€"), new RemoveText(" "), new CutOff(Side.End, 2), new DigitsOnly(), new ReplaceText("/", "-"), new ReplaceText("x", ""),
        new ChangeCase(LetterCase.FirstUpper), new PutInFront("F-"), new AppendColumn("Farbe", " "), new Translate([new WordPair("FALKNER", "Falkner"), new WordPair("ohne", "")]), new ReadNumber(NumberStyle.English),
        new FirstNumber(), new Calculate(Calculation.PlusPercent, 2.5m), new RoundTo(2), new KeepBetween(0.01m), new KeepBetween(Maximum: 100), new KeepBetween(-1, 1), new ReadDate(DateStyle.MonthFirst),
        new ReadYesNo(), new EmptyWhen("auf Anfrage"), new EmptyWhenGtinWrong(), new WhenEmpty("0"), new WhenEmptyColumn("EK 2"), new FixedValue("EUR"), new SavedSteps("k7f3m2q9"),
    ];

    public static IReadOnlyList<RowRule> Rules { get; } =
    [
        new DropWhen(new Condition("Preis", Comparison.IsEmpty)), new KeepWhen(new Condition("Preis", Comparison.IsGreater, "0")) { Title = "Nur mit Preis", Off = true },
        new ReportWhen(new Condition("Preis", Comparison.IsLess, "1")), new ReportHigher(["preis", "p2"], "uvp"), new DropRepeated("Nr", Occurrence.Last), new FillFromAbove("Gruppe"),
        new SortTiers([new Tier("ab2", "p2"), new Tier("ab3", "p3")]), new SavedRowRule("k7f3m2q9"),
    ];

    public static IReadOnlyList<OutputFormat> Formats { get; } =
    [
        new CsvFormat(),
        new CsvFormat { DatePattern = "TT.MM.JJJJ", Delimiter = "\t", Header = false, DecimalSign = '.', Quotes = CsvQuotes.Always, Encoding = OutputEncoding.Windows1252, WindowsLineEnds = false, Yes = "Ja", No = "Nein", GuardFormulas = true },
        new JsonFormat(),
        new JsonFormat { DatePattern = "TT.MM.JJJJ hh:mm:ss", Template = """{"items":[]}""", Path = "items", EmptyFields = EmptyFields.Empty, AsciiOnly = true, Indented = false, WithMark = true },
        new XmlFormat(),
        new XmlFormat { DatePattern = "JJ/MM/TT", Element = "item", Path = "root/items", Template = "<root><items/></root>", EmptyFields = EmptyFields.EmptyText, Indented = false, Yes = "ja", No = "nein" },
    ];

    /// <summary>The kinds that are written down with a name and have no example here.</summary>
    public static IEnumerable<string> Missing() => Missing(Steps).Concat(Missing(Rules)).Concat(Missing(Formats));

    private static IEnumerable<string> Missing<T>(IReadOnlyList<T> examples)
        where T : class => typeof(T).GetCustomAttributes<JsonDerivedTypeAttribute>().Select(kind => kind.DerivedType).Except(examples.Select(example => example.GetType())).Select(kind => kind.Name);
}
