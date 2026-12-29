using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Services.Workbench;

/// <summary>What the form of a rule shows while somebody fills it in: numbers that the list says as well, the rows that stay, and help with the value.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RuleTrialTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Status = "1;A;;5,00;;;;Auslauf\n2;B;;6,00;;;;neu\n3;C;;7,00;;;;Auslauf\n4;D;;8,00;;;;Auslauf\n5;E;;9,00;;;;neu\n6;F;;;;;;alt\n";

    /// <summary>Two rows were left out before, so the rule never sees them. The list says the same as the form.</summary>
    [DbFact]
    public async Task The_form_and_the_list_count_the_rows_that_come_to_the_rule()
    {
        var (person, draft) = await app.BeginEveryAsync(Status);
        await AddAsync(person, draft, RuleStage.Rows, new DropWhen(new Condition("active", Comparison.Is, "neu")));
        var keep = new KeepWhen(new Condition("active", Comparison.Is, "Auslauf"));
        var tried = (await TryAsync(person, draft, RuleStage.Rows, keep))!;
        Assert.Equal((4, 1, false), (tried.Done.Reached, tried.Done.Rows, tried.Done.TakesAll));
        await AddAsync(person, draft, RuleStage.Rows, keep);
        Same(tried.Done, await TallyAsync(RuleStage.Rows, 1));

        // after that nothing is left for another one
        var none = new KeepWhen(new Condition("sku", Comparison.Is, "2"));
        tried = (await TryAsync(person, draft, RuleStage.Result, none))!;
        Assert.Equal((3, 3, true), (tried.Done.Reached, tried.Done.Rows, tried.Done.TakesAll));
        await AddAsync(person, draft, RuleStage.Result, none);
        Same(tried.Done, await TallyAsync(RuleStage.Result, 0));

        async Task<RuleTally> TallyAsync(RuleStage stage, int at) => (await app.CountedAsync(person, draft, new BenchPlace(stage == RuleStage.Rows ? BenchStation.Rows : BenchStation.Result))).RowRules!.Rules[at].Tally!;

        static void Same(RuleTally form, RuleTally list) => Assert.Equal((form.Rows, form.Dropped, form.Reached, form.Ignored, form.Lost), (list.Rows, list.Dropped, list.Reached, list.Ignored, list.Lost));
    }

    /// <summary>The last row of an article threw out the good one before it, and then it went itself.</summary>
    [DbFact]
    public async Task No_article_vanishes_behind_a_rule_against_duplicates_without_a_word()
    {
        var (person, draft) = await app.BeginEveryAsync("A1;Zange;;12,50;;;;\nA2;Feile;;1,00;;;;\nA1;Zange;;auf Anfrage;;;;\n");
        await AddAsync(person, draft, RuleStage.Rows, new DropRepeated("sku", Occurrence.Last));
        var found = await app.FoundAsync(person, draft, "price", ProblemCode.NotANumber);
        await app.ChangeAsync(person, draft, content => found.Advice[0].Apply(content, "price", rule => rule));
        var output = await app.OutputAsync(person, draft);
        Assert.Equal((2, 1), (output.Count.Tally!.Good, output.Count.Tally.Dropped));
        Assert.Equal([typeof(DropWhen), typeof(DropRepeated)], output.Content.Profile.RowRules.Select(rule => rule.GetType()));

        // whoever moves it behind the duplicates by hand is told
        await app.ChangeAsync(person, draft, content => RuleEdit.Sort(content, RuleStage.Rows, [.. StepKeys.Of(content.Profile.RowRules).Reverse()]));
        var moved = (await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Rows))).RowRules!.Rules[1].Tally!;
        Assert.Equal((1, 1), (moved.Dropped, moved.Lost));
    }

    [DbFact]
    public async Task Of_duplicates_the_row_that_stays_is_shown_with_what_is_different()
    {
        var (person, draft) = await app.BeginEveryAsync("A1;Zange;;12,50;1;;;ja\nA2;Feile;;1,00;1;;;ja\nA1;Zange;;13,90;1;;;nein\n");
        foreach (var stage in new[] { RuleStage.Rows, RuleStage.Result })
        {
            var tried = (await TryAsync(person, draft, stage, new DropRepeated("sku", Occurrence.Last)))!;
            var line = Assert.Single(tried.Lines);
            Assert.Equal((2, 4), (line.Number, line.Instead!.Number));
            Assert.Equal(3, tried.Columns.Count); // the number, the price and whether it is active
            Assert.NotEqual(line.Before[1], line.Instead.Before[1]);
            Assert.Equal(line.Before[0], line.Instead.Before[0]);
        }
    }

    [DbFact]
    public async Task What_stands_there_most_often_helps_with_the_value()
    {
        var (person, draft) = await app.BeginEveryAsync(Status);
        Assert.Equal([("Auslauf", 3), ("neu", 2)], await ValuesAsync(RuleStage.Rows, null, "active"));
        Assert.Empty(await ValuesAsync(RuleStage.Rows, null, "sku")); // all different
        await AddAsync(person, draft, RuleStage.Rows, new KeepWhen(new Condition("price", Comparison.IsGreater, "5,50")));
        Assert.Equal([("Auslauf", 2), ("neu", 2)], await ValuesAsync(RuleStage.Rows, null, "active"));
        var key = StepKeys.Of((await app.OutputAsync(person, draft)).Content.Profile.RowRules)[0];
        Assert.Equal([("Auslauf", 3), ("neu", 2)], await ValuesAsync(RuleStage.Rows, key, "active")); // in the place of the rule that is open
        Assert.Empty(await ValuesAsync(RuleStage.Rows, null, "Status")); // no such column

        async Task<IEnumerable<(string, int)>> ValuesAsync(RuleStage stage, string? at, string of) => (await app.BenchAsync(service => service.ValuesAsync(person, draft, stage, at, of))).Select(one => (one.Value.AsText(), one.Rows));
    }

    [DbFact]
    public async Task A_rule_says_when_it_cannot_find_anything()
    {
        var (person, draft) = await app.BeginEveryAsync("1;A;;;2;;;\n2;B;;;3;;;\n");
        Assert.Equal("Rabatt", (await TryAsync(person, draft, RuleStage.Rows, new DropWhen(new Condition("Rabatt", Comparison.IsEmpty))))!.Missing);
        Assert.Equal("price", (await TryAsync(person, draft, RuleStage.Result, new ReportHigher(["weight"], "price")))!.Empty!.Field!.Id);
        Assert.Null((await TryAsync(person, draft, RuleStage.Result, new ReportHigher(["weight"], "weight")))!.Empty);
    }

    /// <summary>The headings have no article number, but something stands in them.</summary>
    [DbFact]
    public async Task A_row_is_named_by_whatever_stands_in_it()
    {
        var (person, draft) = await app.BeginEveryAsync(";;;Zangen;;;;\n1;Zange;;1,00;;;;\n");
        Assert.Equal("Zangen", Assert.Single((await TryAsync(person, draft, RuleStage.Rows, new DropWhen(new Condition("sku", Comparison.IsEmpty))))!.Lines).Title.AsText());
    }

    private Task AddAsync(Person person, long draft, RuleStage stage, RowRule rule) => app.ChangeAsync(person, draft, content => RuleEdit.Add(content, stage, rule, out _));

    private Task<TriedRule?> TryAsync(Person person, long draft, RuleStage stage, RowRule rule) =>
        app.BenchAsync(service => service.TryRuleAsync(person, draft, stage, (content, _) => (RuleEdit.Add(content, stage, rule, out var at), at)));
}
