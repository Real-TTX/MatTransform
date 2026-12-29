using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

/// <summary>What a run tells about each rule: how many rows came to it, and what they have cost.</summary>
public sealed class RuleCountTests
{
    private static readonly DropWhen NoPrice = new(new Condition("Preis", Comparison.IsEmpty));

    [Fact]
    public void Only_rows_that_come_to_a_rule_are_counted()
    {
        using var table = Make.Csv("Nr;Text;Preis\n1;a;5,00\n2;b;\n3;c;\n1;d;6,00\n4;Bogen 1;2;13,50\n");
        var run = Make.Run(table, new Profile { RowRules = [NoPrice, new KeepWhen(new Condition("Nr", Comparison.Is, "3")) { Off = true }, new KeepWhen(new Condition("Nr", Comparison.Is, "3"))], ResultRules = [new DropRepeated("Nr", Occurrence.Last)] }).Check();
        Assert.Equal((4, 2), Of(Stage.Rows, 0)); // nobody knows which cell of the last row stands in which column
        Assert.Equal((0, 0), Of(Stage.Rows, 1));
        Assert.Equal((2, 2), Of(Stage.Rows, 2));
        Assert.Equal((0, 0), Of(Stage.Result, 0));

        (int, int) Of(Stage stage, int rule) => (run.Of(stage, rule).Reached, run.Of(stage, rule).Hits);
    }

    [Fact]
    public void Rows_with_an_error_that_were_not_compared_are_counted()
    {
        using var table = Make.Csv("Nr;Preis\n1;5\n1;x\n;x\n1;6\n");
        var run = Make.Run(table, new Profile { ResultRules = [new DropRepeated("Nr", Occurrence.First)] }, null, Make.Field("Nr"), Make.Field("Preis", FieldType.Money)).Check();
        Assert.Equal((4, 1, 1), (run.Of(Stage.Result, 0).Reached, run.Of(Stage.Result, 0).Hits, run.Of(Stage.Result, 0).Ignored)); // without a number there is nothing to compare
    }

    [Theory]
    [InlineData(Occurrence.First, 3, 2)]
    [InlineData(Occurrence.Last, 2, 5)]
    public void Of_a_duplicate_it_is_known_which_row_stays(Occurrence keep, int first, int instead)
    {
        using var table = Make.Csv("Nr\nA\nA\nB\nA\n");
        var seen = new List<(int, int?)>();
        var report = new RunReport();
        report.LeftOut = (row, _) => seen.Add((row.Number, report.StaysInstead));
        Assert.Equal(2, Make.Run(table, new Profile { RowRules = [new DropRepeated("Nr", keep), new DropWhen(new Condition("Nr", Comparison.Is, "C"))] }).Rows(report).Count());
        Assert.Equal((first, instead), seen[0]);
    }

    /// <summary>The last row of an article throws out the others and is left out itself, so nothing is left of it.</summary>
    [Fact]
    public void An_article_that_is_gone_altogether_is_counted_at_the_rule_that_has_taken_its_last_row()
    {
        using var table = Make.Csv("Nr;Preis\nA1;12,50\nA2;1\nA1;\nA3;\n");
        DropRepeated twice = new("Nr", Occurrence.Last);
        Assert.Equal(1, Make.Run(table, new Profile { RowRules = [twice, NoPrice] }).Check().Of(Stage.Rows, 1).Lost); // A3 was there once only
        Assert.Equal(1, Make.Run(table, new Profile { RowRules = [twice], ResultRules = [NoPrice] }).Check().Of(Stage.Result, 0).Lost);
        Assert.Equal(0, Make.Run(table, new Profile { RowRules = [NoPrice, twice] }).Check().Of(Stage.Rows, 0).Lost);
        Assert.Equal(1, Make.Run(table, new Profile { RowRules = [twice, twice, NoPrice] }).Check().Of(Stage.Rows, 2).Lost); // still one article
        Assert.Equal(0, Make.Run(table, new Profile { RowRules = [twice, new DropRepeated("Preis", Occurrence.Last)] }).Check().Of(Stage.Rows, 1).Lost); // duplicates again: another row stays
    }

    [Theory]
    [InlineData(Occurrence.First)]
    [InlineData(Occurrence.Last)]
    public void Lost_articles_are_those_of_which_nothing_is_left(Occurrence keep)
    {
        var random = new Random(7);
        for (var i = 0; i < 300; i++)
        {
            var rows = Enumerable.Range(0, 30).Select(_ => (Number: random.Next(12), Price: random.Next(4), Name: random.Next(5))).ToList();
            using var table = Make.Csv("Nr;Preis;Name\n" + string.Concat(rows.Select(row => $"{row.Number};{row.Price};{row.Name}\n")));
            var profile = new Profile { RowRules = [new DropRepeated("Nr", keep), new DropWhen(new Condition("Preis", Comparison.Is, "0"))], ResultRules = [new KeepWhen(new Condition("Name", Comparison.IsNot, "3"))] };
            var report = new RunReport();
            var there = Make.Run(table, profile).Rows(report).Select(row => row.Values[0].AsText()).ToHashSet();
            var gone = rows.GroupBy(row => row.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)).Count(article => article.Count() > 1 && !there.Contains(article.Key));
            Assert.Equal(gone, report.Of(Stage.Rows, 1).Lost + report.Of(Stage.Result, 0).Lost);
        }
    }

    /// <summary>Two profiles side by side take turns with every row, and each comes to what it comes to alone.</summary>
    [Theory]
    [InlineData(Occurrence.First)]
    [InlineData(Occurrence.Last)]
    public void Rows_that_somebody_hands_over_one_by_one_come_out_the_same(Occurrence keep)
    {
        using var table = Make.Csv("Nr;Preis\n1;5\n2;\n1;6\n3;7\n2;8\n");
        Profile[] profiles = [new() { RowRules = [new FillFromAbove("Preis"), new DropRepeated("Nr", keep)] }, new() { RowRules = [NoPrice], ResultRules = [new DropRepeated("Nr", keep)] }];
        var next = profiles.Select(profile => Make.Run(table, profile).Start(table.Rows())).ToList();
        var lines = profiles.Select(_ => new List<string>()).ToList();
        foreach (var row in table.Rows())
        {
            for (var i = 0; i < next.Count; i++)
            {
                if (next[i](row) is { } result)
                {
                    lines[i].Add(string.Join('|', result.Values.Select(value => value.AsText())));
                }
            }
        }

        Assert.All(profiles.Zip(lines), one => Assert.Equal(Make.Run(table, one.First).Lines(), one.Second));
    }
}
