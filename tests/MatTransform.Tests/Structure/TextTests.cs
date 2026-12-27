using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Core.Seed;
using MatTransform.Core.Targets;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Tests.Structure;

/// <summary>Every text that the code asks for is there in both languages, and there is none that nobody asks for.</summary>
public sealed partial class TextTests
{
    static TextTests() => AllTexts.Load();

    private static readonly IReadOnlyList<Source> Code = Repository.Files("src", ".cs", ".cshtml");

    /// <summary>Each text with the file it stands in.</summary>
    private static readonly IReadOnlyList<(Source File, string Key, JsonElement Value)> Texts =
        [.. Repository.Files("src", ".json").Where(file => file.Path.Contains("/Texts/", StringComparison.Ordinal))
            .SelectMany(file => JsonDocument.Parse(file.Text).RootElement.EnumerateObject().Select(text => (file, text.Name, text.Value)))];

    private static readonly HashSet<string> Keys = [.. Texts.Select(text => text.Key)];

    /// <summary>The key of what the engine says in codes: the type and one of its names.</summary>
    private const string Choices = "*.*";

    /// <summary>What stands in the history of a delivery.</summary>
    private static readonly string[] OfDeliveries = [nameof(LogAction.FileImported), nameof(LogAction.FileRead), nameof(LogAction.FileUnreadable), nameof(LogAction.FileFailed), nameof(LogAction.FileRetried), nameof(LogAction.ProfileBegun),
        nameof(LogAction.ProfileChosen), nameof(LogAction.ProfileReleased), nameof(LogAction.ProfileGone), nameof(LogAction.ProfileSaved), nameof(LogAction.Calculated), nameof(LogAction.CalculationFailed), nameof(LogAction.FilesWritten),
        nameof(LogAction.ProfileRecognised), nameof(LogAction.ColumnMissing), nameof(LogAction.QuestionAnswered), nameof(LogAction.OutputKept), nameof(LogAction.CalculatedAgain)];

    /// <summary>What a star can stand for where a key is put together from pieces.</summary>
    private static IEnumerable<string> RowKinds => new[] { RuleStage.Rows, RuleStage.Result }.SelectMany(stage => RowCatalog.For(stage, inFile: true)).Select(offer => offer.Key).Distinct();

    private static readonly Dictionary<string, Func<IEnumerable<string>>> Families = new()
    {
        [Choices] = ChoicesOfTheEngine,
        ["ProblemCode.*.Do"] = Enum.GetNames<ProblemCode>,
        ["ProblemCode.*.Short"] = Enum.GetNames<ProblemCode>,
        ["OutputProblem.*"] = Enum.GetNames<OutputProblem>,
        ["Step.*"] = () => StepCatalog.For(RuleStage.Field, inFile: true).Select(offer => offer.Key),
        ["Step.*.Text"] = () => StepCatalog.For(RuleStage.Field, inFile: true).Select(offer => offer.Key),
        ["Step.ReadNumber.*"] = Enum.GetNames<NumberStyle>,
        ["Step.ReadDate.*"] = Enum.GetNames<DateStyle>,
        ["Step.Calculate.*.Line"] = Enum.GetNames<Engine.Rules.Calculation>,
        ["OutputKind.*"] = Enum.GetNames<OutputKind>,
        ["Separator.*"] = Enum.GetNames<Separator>,
        ["DateChoice.*"] = Enum.GetNames<DateChoice>,
        ["Bench.List.*"] = () => [nameof(FileKind.Excel), nameof(FileKind.Json), nameof(FileKind.Xml)],
        ["Sample.Field.*"] = () => SampleTarget.FieldKeys,
        ["Sample.FieldText.*"] = () => SampleTarget.DescribedKeys,
        ["Role.*"] = Enum.GetNames<AppRole>,
        ["RoleText.*"] = Enum.GetNames<AppRole>,
        ["Log.*"] = Enum.GetNames<LogAction>,
        ["BackupTrouble.*"] = Enum.GetNames<BackupTrouble>,
        ["BackupOccasion.*"] = Enum.GetNames<BackupOccasion>,
        ["RestoreArea.*"] = Enum.GetNames<RestoreArea>,
        ["Rule.RestoreNeeds.*"] = () => [nameof(RestoreArea.Targets), nameof(RestoreArea.Outputs), nameof(RestoreArea.Rules)],
        ["FileTrouble.*"] = Enum.GetNames<FileTrouble>,
        ["FileTrouble.*.Do"] = Enum.GetNames<FileTrouble>,
        ["History.*"] = () => [.. OfDeliveries, .. new[] { nameof(LogAction.FileRead), nameof(LogAction.Calculated), nameof(LogAction.FilesWritten) }.Select(name => name + ".One"), "WrittenAlone", "WrittenAlone.One"],
        ["Check.*"] = () => [.. Enum.GetNames<CheckCode>().Except([nameof(CheckCode.Unreadable)]), .. new[] { nameof(CheckCode.ColumnsMissing), nameof(CheckCode.RulesMissing), nameof(CheckCode.RuleFieldsGone), nameof(CheckCode.FieldsGone) }.Select(name => name + ".One")],
        ["RuleLack.*"] = Enum.GetNames<RuleFault>,
        ["RowRules.Lack.*"] = Enum.GetNames<RuleFault>,
        ["RowRules.Show.*"] = Enum.GetNames<RowShow>,
        ["RowRule.*"] = () => RowKinds,
        ["RowRule.*.Title"] = () => RowKinds.Except([nameof(SavedRowRule)]),
        ["RowRule.*.Text"] = () => RowKinds,
        ["RowRule.DropRepeated.Line.*"] = Enum.GetNames<Occurrence>,
        ["Comparison.*.Clause"] = Enum.GetNames<Comparison>,
        ["Comparison.*.Sentence"] = Enum.GetNames<Comparison>,
        ["Effect.*"] = () => [nameof(RuleEffect.Drops), nameof(RuleEffect.Changes), nameof(RuleEffect.Reports)],
        ["Effect.*.One"] = () => [nameof(RuleEffect.Drops), nameof(RuleEffect.Changes), nameof(RuleEffect.Reports)],
        ["Solve.Fault.*"] = Enum.GetNames<SolutionFault>,
        ["Solve.Fault.*.One"] = Enum.GetNames<SolutionFault>,
        ["AnswerKind.*"] = Enum.GetNames<AnswerKind>,
        ["Profiles.Part.*"] = () => Enum.GetNames<VersionPart>().Except([nameof(VersionPart.Field)]),
        ["VersionPart.*"] = () => [.. Enum.GetNames<VersionPart>(), nameof(VersionPart.NextTime) + ".Asks"],
        ["VersionOrigin.*"] = () => [.. Enum.GetNames<VersionOrigin>(), nameof(VersionOrigin.Answered) + ".Many"],
        ["State.*"] = Enum.GetNames<DeliveryState>,
        ["Deliveries.Show.*"] = Enum.GetNames<DeliveryFilter>,
        ["LogPage.*"] = Enum.GetNames<LogFilter>,
        ["LogLevel.*"] = Enum.GetNames<Severity>,
        ["Mail.*.Subject"] = Enum.GetNames<MailKind>,
        ["Mail.*.Text"] = Enum.GetNames<MailKind>,
        ["Mail.*.Button"] = () => [nameof(MailKind.Invitation), nameof(MailKind.PasswordLink)],
        ["Mail.*.After"] = () => [nameof(MailKind.Invitation), nameof(MailKind.PasswordLink)],
        ["MailTrouble.*"] = Enum.GetNames<MailTrouble>,
        ["Theme.*"] = () => ["system", Themes.Light, Themes.Dark],
        ["Error.*"] = Statuses,
        ["Error.*.Text"] = Statuses,
    };

    [Fact]
    public void Every_text_is_there_once_in_both_languages_and_with_the_same_places_for_values()
    {
        Assert.True(Texts.Count > 50, "The texts were not found.");
        var wrong = Texts.GroupBy(text => text.Key).Where(group => group.Count() > 1).Select(group => $"{group.Key}: more than once, {string.Join(", ", group.Select(text => text.File.Path).Distinct())}").ToList();
        foreach (var (file, key, value) in Texts)
        {
            var languages = value.EnumerateObject().ToDictionary(text => text.Name, text => text.Value.GetString() ?? "");
            if (!languages.Keys.Order().SequenceEqual(["de", "en"]))
            {
                wrong.Add($"{file.Path}: {key} is there in {string.Join(", ", languages.Keys)}");
                continue;
            }

            foreach (var (language, text) in languages)
            {
                if (string.IsNullOrWhiteSpace(text) || text != text.Trim() || Place().Replace(text, "").AsSpan().IndexOfAny('{', '}') >= 0)
                {
                    wrong.Add($"{file.Path}: {key} ({language}) is empty, has blanks at an end or a lonely bracket");
                }
            }

            var (german, english) = (Places(languages["de"]), Places(languages["en"]));
            if (!german.SequenceEqual(english))
            {
                wrong.Add($"{file.Path}: {key} has {{{string.Join("}, {", german)}}} in German and {{{string.Join("}, {", english)}}} in English");
            }
        }

        Repository.Clean(wrong);
    }

    [Fact]
    public void Every_text_that_is_asked_for_exists()
    {
        var wrong = new List<string>();
        foreach (var (at, key) in Asked())
        {
            if (!key.Contains('*', StringComparison.Ordinal))
            {
                if (!Keys.Contains(key))
                {
                    wrong.Add($"{at}: {key}");
                }
            }
            else if (!Families.TryGetValue(key, out var family))
            {
                wrong.Add($"{at}: say in Families what the star in {key} can stand for");
            }
            else
            {
                wrong.AddRange(family().Select(name => Whole(key, name)).Where(one => !Keys.Contains(one)).Select(one => $"{at}: {one}"));
            }
        }

        Repository.Clean(wrong);
    }

    [Fact]
    public void Each_text_gets_as_many_values_as_it_has_places()
    {
        var places = Texts.DistinctBy(text => text.Key).ToDictionary(text => text.Key, text => Places(text.Value.GetProperty("de").GetString()!).Count);
        var (compared, wrong) = (0, new List<string>());
        foreach (var call in Calls().Where(call => call.Values is not null))
        {
            // of two texts to choose from, one may need less than the other
            var known = CSharp.Values(call.Code, call.Start, call.End).Where(places.ContainsKey).ToList();
            if (known.Count > 0)
            {
                compared++;
                var needed = known.Max(key => places[key]);
                if (call.Values != needed)
                {
                    wrong.Add($"{call.At}: {string.Join(" or ", known)} has {needed} places and gets {call.Values} values");
                }

                if (call.Counts)
                {
                    wrong.AddRange(known.Where(key => places.GetValueOrDefault(key + ".One") > 0).Select(key => $"{call.At}: {key}.One gets no value"));
                }
            }
        }

        Assert.True(compared > 10, "The calls were not found.");
        Repository.Clean(wrong);
    }

    [Fact]
    public void There_is_no_text_that_nobody_asks_for()
    {
        var used = Asked().SelectMany(ask => Families.TryGetValue(ask.Key, out var family) ? family().Select(name => Whole(ask.Key, name)) : [ask.Key]).ToHashSet();
        Repository.Clean(Texts.Where(text => !used.Contains(text.Key)).Select(text => $"{text.File.Path}: {text.Key}"));
    }

    [Fact]
    public void A_text_that_exists_twice_is_noticed_every_time_and_not_only_once()
    {
        var before = TextCatalog.Keys.Count();
        var clash = new Files("""{ "Test.New": { "de": "neu", "en": "new" }, "Rule.Email": { "de": "Hallo", "en": "Hello" } }""");
        for (var i = 0; i < 2; i++)
        {
            Assert.Contains("Rule.Email", Assert.Throws<InvalidOperationException>(() => TextCatalog.Add(clash)).Message, StringComparison.Ordinal);
        }

        Assert.ThrowsAny<JsonException>(() => TextCatalog.Add(new Files("""{ "Test.Same": { "de": "a", "en": "a" }, "Test.Same": { "de": "b", "en": "b" } }""")));
        Assert.Equal(before, TextCatalog.Keys.Count());
    }

    [Fact]
    public void A_missing_text_shows_its_key_and_an_unknown_language_gets_German()
    {
        Assert.Equal("[Rule.Nothing]", TextCatalog.Get("de", "Rule.Nothing", 1));
        Assert.Equal(("Höchstens 5 Zeichen.", "At most 5 characters.", "Höchstens 5 Zeichen."), (TextCatalog.Get("de", "Rule.TooLong", 5), TextCatalog.Get("en", "Rule.TooLong", 5), TextCatalog.Get("fr", "Rule.TooLong", 5)));
    }

    [Theory]
    [InlineData("en", "en")]
    [InlineData(" EN ", "en")]
    [InlineData("de", "de")]
    [InlineData("fr", "de")]
    [InlineData("", "de")]
    [InlineData(null, "de")]
    public void Whatever_somebody_claims_as_the_language_it_is_one_of_ours(string? claimed, string language) => Assert.Equal(language, Languages.Read(claimed));

    /// <summary>Every key the code asks for: in the calls, and as any string that looks like a key, because many are handed on by a helper.</summary>
    private static IEnumerable<(string At, string Key)> Asked()
    {
        var areas = string.Join('|', Keys.Select(key => key.Split('.')[0]).Distinct());
        var looksLikeOne = new Regex($"\"((?:{areas})(?:\\.[A-Za-z0-9-]+)+)\"");
        foreach (var file in Code)
        {
            foreach (Match match in looksLikeOne.Matches(WithoutComments(file)))
            {
                yield return (file.At(match.Index), match.Groups[1].Value);
            }
        }

        foreach (var call in Calls())
        {
            foreach (var key in CSharp.Values(call.Code, call.Start, call.End, follow: 3).Select(key => Stars().Replace(key, "*")).Where(key => key != "*"))
            {
                yield return (call.At, key);
                if (call.Counts)
                {
                    yield return (call.At, key + ".One");
                }
            }
        }
    }

    /// <summary>The calls that get a text, with the place of the key and the number of values, where that can be seen.</summary>
    private static IEnumerable<(string At, string Code, int Start, int End, int? Values, bool Counts)> Calls()
    {
        foreach (var file in Code)
        {
            var code = WithoutComments(file);
            foreach (Match call in Call().Matches(code))
            {
                var arguments = CSharp.Arguments(code, call.Index + call.Length - 1);
                var counts = call.Value.EndsWith("Count(", StringComparison.Ordinal) || call.Value.EndsWith("CountOf(", StringComparison.Ordinal);
                var place = counts || call.Value == "TextCatalog.Get(" ? 1 : 0;
                if (arguments.Count <= place || code[arguments[place].Start..arguments[place].End].TrimStart().StartsWith("string ", StringComparison.Ordinal))
                {
                    continue; // the method itself
                }

                int? values = call.Value.EndsWith("Has(", StringComparison.Ordinal) ? null : counts ? 1
                    : call.Value.StartsWith("new", StringComparison.Ordinal) ? Math.Max(0, arguments.Count - 2) : arguments.Count - 1 - place;
                yield return (file.At(call.Index), code, arguments[place].Start, arguments[place].End, values, counts);
            }
        }
    }

    private static string WithoutComments(Source file) => file.Path.EndsWith(".cshtml", StringComparison.Ordinal) ? Razor.WithoutComments(file.Text) : CSharp.WithoutComments(file.Text);

    private static List<string> Places(string text) => [.. Place().Matches(text).Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];

    private static string Whole(string key, string name) => key == Choices ? name : key.Replace("*", name, StringComparison.Ordinal);

    /// <summary>
    /// Whatever somebody can choose or read from the engine: every member of its public enums and every kind of a step, a rule and a format. So a new code cannot come without its sentence.
    /// </summary>
    private static IEnumerable<string> ChoicesOfTheEngine()
    {
        Type[] neverShown = [typeof(ValueKind), typeof(DateEvidence), typeof(NumberEvidence)];
        var types = typeof(Step).Assembly.GetExportedTypes();
        var choices = types.Where(type => type.IsEnum).Except(neverShown).Concat([typeof(FieldGroup), typeof(StepGroup), typeof(RuleStage)]);
        var kinds = new[] { typeof(Step), typeof(RowRule), typeof(OutputFormat) }.SelectMany(type => type.GetCustomAttributes<JsonDerivedTypeAttribute>().Select(kind => type.Name + "." + kind.DerivedType.Name));
        return choices.SelectMany(type => Enum.GetNames(type).Select(name => type.Name + "." + name)).Concat(kinds);
    }

    /// <summary>The statuses the page of the errors knows, read from its code.</summary>
    private static IEnumerable<string> Statuses() => Status().Matches(Code.Single(file => file.Path.EndsWith("/Pages/Error.cshtml.cs", StringComparison.Ordinal)).Text).Select(match => match.Value).Distinct();

    [GeneratedRegex(@"(?<![\w.])T[\[(]|\bPageTexts\.Get\(|\bTextCatalog\.(Get|Has)\(|\bnew RuleException\(|\b(T|texts)\.Count\(|\bPageTexts\.CountOf\(")]
    private static partial Regex Call();

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Place();

    [GeneratedRegex(@"\b[45]\d\d\b")]
    private static partial Regex Status();

    [GeneratedRegex(@"\*{2,}")]
    private static partial Regex Stars();

    /// <summary>A program whose only content is one file of texts.</summary>
    private sealed class Files(string json) : Assembly
    {
        public override string[] GetManifestResourceNames() => ["Test.Texts.test.json"];

        public override Stream GetManifestResourceStream(string name) => new MemoryStream(Encoding.UTF8.GetBytes(json));
    }
}
