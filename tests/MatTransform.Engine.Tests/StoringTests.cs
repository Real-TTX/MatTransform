using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;

namespace MatTransform.Engine.Tests;

/// <summary>What somebody has set up lies in a database for years. Each part of it comes back as it was, whatever order its names have there.</summary>
public sealed class StoringTests
{
    private static readonly Step[] Steps =
    [
        new TidySpaces(), new TidySpaces { Off = true }, new RemoveText("€"), new CutOff(Side.End, 2), new DigitsOnly(), new ReplaceText(",", "."), new ReplaceText("x", ""), new ChangeCase(LetterCase.FirstUpper),
        new PutInFront("F-"), new AppendColumn("Farbe", " "), new Translate([new WordPair("FALKNER", "Falkner"), new WordPair("", "")]), new Translate([]), new ReadNumber(NumberStyle.English), new FirstNumber(),
        new Calculate(Calculation.PlusPercent, 2.5m), new RoundTo(2), new KeepBetween(), new KeepBetween(0.01m), new KeepBetween(Maximum: 100), new KeepBetween(-1, 1), new ReadDate(DateStyle.MonthFirst), new ReadYesNo(),
        new EmptyWhen("auf Anfrage"), new EmptyWhenGtinWrong(), new WhenEmpty("0"), new WhenEmptyColumn("EK 2"), new FixedValue("EUR"), new SavedSteps("k7f3m2q9"),
    ];

    private static readonly RowRule[] Rules =
    [
        new DropWhen(new Condition("Preis", Comparison.IsEmpty)), new KeepWhen(new Condition("Preis", Comparison.IsGreater, "0")) { Title = "Nur mit Preis", Off = true }, new ReportWhen(new Condition("Preis", Comparison.IsLess, "1")),
        new ReportHigher(["preis", "p2"], "uvp"), new DropRepeated("Nr", Occurrence.Last), new FillFromAbove("Gruppe"), new SortTiers([new Tier("ab2", "p2"), new Tier("ab3", "p3")]), new SavedRowRule("k7f3m2q9"),
    ];

    private static readonly OutputFormat[] Formats =
    [
        new CsvFormat(),
        new CsvFormat { DatePattern = "TT.MM.JJJJ", Delimiter = "\t", Header = false, DecimalSign = '.', Quotes = CsvQuotes.Always, Encoding = OutputEncoding.Windows1252, WindowsLineEnds = false, Yes = "Ja", No = "Nein", GuardFormulas = true },
        new JsonFormat(),
        new JsonFormat { DatePattern = "TT.MM.JJJJ", Template = """{"items":[]}""", Path = "items", EmptyFields = EmptyFields.Empty, AsciiOnly = true, Indented = false, WithMark = true },
        new XmlFormat(),
        new XmlFormat { DatePattern = "TT.MM.JJJJ", Element = "item", Path = "root/items", Template = "<root><items/></root>", EmptyFields = EmptyFields.EmptyText, Indented = false, Yes = "ja", No = "nein" },
    ];

    private static readonly VocabularyEntry[] Entries = [new SameNameEntry(), new WordEntry("Art*Nr*", "nr")];

    public static TheoryData<object, Type> Parts
    {
        get
        {
            var parts = new TheoryData<object, Type>();
            Add(Steps);
            Add(Rules);
            Add(Formats);
            Add(Entries);
            parts.Add(new TargetField("p", "Preis", "price", FieldType.Money), typeof(TargetField));
            parts.Add(new TargetField("p", "Preis", "price", FieldType.Money) { Required = true, Minimum = 0.01m, Maximum = 100 }, typeof(TargetField));
            parts.Add(new Output("Webshop", new CsvFormat()), typeof(Output));
            parts.Add(new Output("Webshop", new XmlFormat()) { Fields = ["p", "nr"], AllOtherFields = true, FileName = "{datei}" }, typeof(Output));
            parts.Add(new Profile(), typeof(Profile));
            parts.Add(
                new Profile
                {
                    Reading = new ReadOptions { Kind = FileKind.Delimited, List = "Preise", HeaderRow = 3, Delimiter = ';', Encoding = TextEncoding.Windows1252 },
                    Numbers = NumberStyle.German,
                    Dates = DateStyle.DayFirst,
                    TimeZone = "Europe/Berlin",
                    RowRules = Rules,
                    SharedSteps = [new SharedStep("s1", new TidySpaces())],
                    SharedForAllFields = true,
                    Fields = [new FieldMapping("p"), new FieldMapping("nr", "Artikel") { Steps = Steps, WithoutShared = ["s1"] }],
                    ResultRules = Rules,
                },
                typeof(Profile));
            return parts;

            void Add<T>(T[] all) => Array.ForEach(all, part => parts.Add(part!, typeof(T)));
        }
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void Every_part_comes_back_as_it_was(object part, Type type)
    {
        var json = JsonSerializer.Serialize(part, type, Profile.Json);
        Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize(json, type, Profile.Json), type, Profile.Json));

        // a kind behind its settings is what a database makes of it that sorts the names
        var sorted = Sorted(JsonNode.Parse(json))!.ToJsonString();
        Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize(sorted, type, Profile.Json), type, Profile.Json));
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void A_part_that_has_to_be_there_is_missed(object part, Type type)
    {
        foreach (var needed in part.GetType().GetConstructors().SelectMany(constructor => constructor.GetParameters()).Where(parameter => !parameter.HasDefaultValue))
        {
            var json = JsonSerializer.SerializeToNode(part, type, Profile.Json)!.AsObject();
            Assert.True(json.Remove(JsonNamingPolicy.CamelCase.ConvertName(needed.Name!)), $"{type.Name} has no {needed.Name}");
            Assert.Throws<JsonException>(() => json.Deserialize(type, Profile.Json));
        }
    }

    [Fact]
    public void Every_kind_is_looked_at()
    {
        Assert.Empty(Kinds<Step>().Except(Steps.Select(step => step.GetType())));
        Assert.Empty(Kinds<RowRule>().Except(Rules.Select(rule => rule.GetType())));
        Assert.Empty(Kinds<OutputFormat>().Except(Formats.Select(format => format.GetType())));
        Assert.Empty(Kinds<VocabularyEntry>().Except(Entries.Select(entry => entry.GetType())));

        static IEnumerable<Type> Kinds<T>() => typeof(T).GetCustomAttributes<JsonDerivedTypeAttribute>().Select(kind => kind.DerivedType);
    }

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject parent => new JsonObject(parent.OrderBy(child => child.Key, StringComparer.Ordinal).Select(child => KeyValuePair.Create(child.Key, Sorted(child.Value)))),
        JsonArray list => new JsonArray([.. list.Select(Sorted)]),
        _ => node?.DeepClone(),
    };
}
