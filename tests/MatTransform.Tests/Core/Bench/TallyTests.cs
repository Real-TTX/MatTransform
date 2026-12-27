using System.Text;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Tests.Core.Bench;

/// <summary>Spellings, and what one pass over the rows counts.</summary>
public sealed class TallyTests
{
    private static readonly TargetField[] Fields = [new("name", "Name", "name", FieldType.Text), new("price", "Preis", "price", FieldType.Money) { Required = true }];

    [Theory]
    [InlineData("2,49 €", "p0,0 €")]
    [InlineData("1.249,00 €", "p0.0,0 €")]
    [InlineData("4006381000001", "n13")]
    [InlineData(" 12 ", "n2")]
    [InlineData("auf Anfrage", "t")]
    [InlineData("   ", "e")]
    [InlineData("", "e")]
    public void Values_that_are_written_alike_have_one_spelling(string value, string spelling) => Assert.Equal(spelling, Spelling.Of(Value.Of(value)));

    [Fact]
    public void A_long_text_with_numbers_has_the_spelling_of_a_text()
    {
        Assert.Equal(Spelling.PlainText, Spelling.Of(Value.Of(string.Concat(Enumerable.Range(1, 30).Select(i => $"a{i} ")))));
        Assert.Equal((SpellingKind.Digits, 13), (Spelling.KindOf("n13"), Spelling.DigitsOf("n13")));
        Assert.Equal(41, Spelling.Of(Value.Of(new string('x', 39) + "1")).Length);
        Assert.Matches("^[0-9a-f]{8}$", Spelling.IdOf("t"));
    }

    [Fact]
    public void One_pass_counts_spellings_causes_and_what_shared_steps_change()
    {
        string[] rows = ["A;2,49", "B;auf Anfrage", " C ;12,90", "D;auf Anfrage", "E;a. A.", "F;1.249,00", "G;", "H;2,49", "I;2,49", "K;12,90", "L;12,90"];
        var profile = ProfileEdit.AddStep(new(with(), "t", []), ProfileEdit.All, new TidySpaces(), out _).Profile;
        var tally = Count(rows, profile, out var kept);

        Assert.Equal((11, 7, 4, 0), (tally.Read, tally.Good, tally.HeldBack, tally.Dropped));
        var unreadable = Assert.Single(tally.Of("price"), finding => finding.Code == ProblemCode.NotANumber);
        Assert.Equal((3, true, false), (unreadable.Rows, unreadable.Blocks, unreadable.HasMore));
        Assert.Equal([new("auf Anfrage", 2), new("a. A.", 1)], unreadable.Values);
        Assert.Equal([3, 5, 6], unreadable.FirstRows);
        Assert.Equal(1, Assert.Single(tally.Of("price"), finding => finding.Code == ProblemCode.Missing).Rows);

        var price = tally.Columns["Preis"];
        Assert.Equal(6, price.Values!.Count);
        Assert.Equal([("=2,49", 3, false), ("=12,90", 3, false), ("=auf Anfrage", 2, true)], price.Values.Take(3).Select(value => (value.Spelling, value.Rows, value.BadFor.Contains("price"))));
        Assert.Contains(price.Shapes, shape => shape.Spelling == "p0,0" && shape.Rows == 6 && shape.BadFor.Count == 0);

        var change = tally.Shared["name"];
        Assert.Equal((1, " C ", "C"), (change.Rows, change.Before.AsText(), change.After.Value.AsText()));
        Assert.Superset(new HashSet<int> { 3, 4, 5, 6 }, kept.ToHashSet());

        static Profile with() => new() { Fields = [new FieldMapping("name", "Name"), new FieldMapping("price", "Preis")] };
    }

    [Fact]
    public void Many_values_are_counted_by_their_spelling_only()
    {
        var tally = Count([.. Enumerable.Range(1, 500).Select(i => $"N{i};{i},00 €")], new Profile { Fields = [new FieldMapping("price", "Preis")] }, out var kept);
        var price = tally.Columns["Preis"];
        Assert.Null(price.Values);
        Assert.Equal(("p0,0 €", 500), (Assert.Single(price.Shapes).Spelling, price.Shapes[0].Rows));
        Assert.InRange(kept.Count, 1, 60);
    }

    /// <summary>The numbers of the workbench and those of a run must never differ.</summary>
    [Fact]
    public void The_numbers_are_those_of_a_run()
    {
        var rows = Enumerable.Range(1, 400).Select(i => $"N{i % 7};{(i % 11 == 0 ? "Tagespreis" : i % 13 == 0 ? "" : $"{i},5")}").ToArray();
        var profile = new Profile { Fields = [new FieldMapping("name", "Name"), new FieldMapping("price", "Preis")] };
        var tally = Count(rows, profile, out _);
        using var table = Open(rows);
        var report = new Engine.Running.RunReport();
        _ = Input(profile).On(table).Rows(report).Count();
        Assert.Equal((report.Read, report.Good, report.HeldBack, report.Dropped), (tally.Read, tally.Good, tally.HeldBack, tally.Dropped));
        Assert.Equal(report.Findings.Select(finding => (finding.FieldId, finding.Code, finding.Rows)).Order(), tally.Findings.Select(finding => (finding.Field, finding.Code, finding.Rows)).Order());
    }

    [Fact]
    public void Another_choice_of_files_does_not_count_anew()
    {
        var input = Input(new Profile { Fields = [new FieldMapping("name", "Name")] });
        var other = input with { Outputs = [new RunOutput("csv", "Webshop", new Engine.Writing.Output("Webshop", new Engine.Writing.CsvFormat()))] };
        Assert.Equal(input.InputHash(), other.InputHash());
        Assert.NotEqual(input.OutputHash(), other.OutputHash());
        Assert.NotEqual(input.InputHash(), (input with { Profile = new Profile { Fields = [new FieldMapping("name", "Preis")] } }).InputHash());
    }

    private static Tally Count(string[] rows, Profile profile, out List<int> kept)
    {
        var first = new List<int>();
        using var table = Open(rows);
        var tally = Tallying.Run(table, Input(profile), table.Rows(), row => first.Add(row.Number));
        kept = first;
        return tally;
    }

    private static RunInput Input(Profile profile) => new(profile, Fields, new Dictionary<string, MatTransform.Core.Documents.RuleContent>(), new Dictionary<string, string>(), [], []);

    private static SourceTable Open(string[] rows) => SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes("Name;Preis\n" + string.Join('\n', rows) + "\n")), "list.csv");
}
