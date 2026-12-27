using System.Globalization;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Services.Workbench;

/// <summary>A button at a finding is a promise: with one click the finding is gone, and nothing else has become wrong.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SolutionTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Good = "9001;Hammer;4006381333931;12,50;1,5;10;31.01.2027;ja\n9002;Zange;4006381333931;13,50;2,5;20;30.01.2027;nein\n";

    [DbTheory]
    [InlineData("price", "1;A;;auf Anfrage;;;;\n2;B;;auf Anfrage;;;;", ProblemCode.NotANumber, "EmptyWhen|DropWhen")] // the price may be empty here
    [InlineData("pack", "1;A;;1,00;;ab 12 Stk;;", ProblemCode.NotANumber, "FirstNumber|DropWhen")]
    [InlineData("pack", "1;A;;1,00;;ab 12 Stk;;\n2;B;;1,00;;auf Anfrage;;", ProblemCode.NotANumber, "EmptyWhen,FirstNumber")]
    [InlineData("pack", "1;A;;1,00;;2,5;;", ProblemCode.NotWhole, "RoundTo|Target")]
    [InlineData("gtin", "1;A;4006381333932;1,00;;;;", ProblemCode.GtinCheckDigit, "EmptyWhenGtinWrong")]
    [InlineData("since", "1;A;;1,00;;;sofort;", ProblemCode.NotADate, "EmptyWhen|DropWhen")]
    [InlineData("since", "1;A;;1,00;;;2027/31/01;", ProblemCode.NotADate, "DropWhen")]
    [InlineData("sku", ";A;4006381333931;1,00;;;;ja", ProblemCode.Missing, "DropWhen|WhenEmpty?")]
    [InlineData("sku", ";Zangen;;;;;;", ProblemCode.Missing, "DropWhen")] // a heading
    [InlineData("active", "1;A;;1,00;;;;vielleicht", ProblemCode.NotYesNo, "Translate?")]
    [InlineData("weight", "1;A;;1,00;12.345,00.1;;;", ProblemCode.NotANumber, "DropWhen")]
    public async Task What_a_button_promises_comes_true(string field, string rows, ProblemCode code, string expected)
    {
        var (person, draft) = await BeginAsync(Good + rows);
        var place = new BenchPlace(BenchStation.Fields, field);
        await app.ChangeAsync(person, draft, content => content with { Profile = content.Profile with { Fields = [.. content.Profile.Fields.Select(one => one with { Steps = [] })] } }); // without what was proposed
        var before = await app.CountedAsync(person, draft, place);
        var found = Assert.Single(before.Field!.Findings, one => one.Finding.Code == code);
        Assert.Equal(expected, string.Join('|', found.Advice.Select(Name)));
        foreach (var advice in found.Advice.Where(advice => advice.Solves))
        {
            var content = before.Content;
            await app.ChangeAsync(person, draft, now => advice.Apply(now, field));
            var after = await app.CountedAsync(person, draft, place);
            Assert.DoesNotContain(after.Field!.Findings, one => one.Finding.Code == code);
            Assert.Equal((found.Finding.Blocks ? before.Count.Tally!.HeldBack - found.Finding.Rows : 0, advice.Rule is null ? 0 : found.Finding.Rows), (after.Count.Tally!.HeldBack, after.Count.Tally.Dropped));
            await app.ChangeAsync(person, draft, _ => content);
        }
    }

    /// <summary>The rule looks at the column. When a step has made another number of it, the rule would mean other articles.</summary>
    [DbFact]
    public async Task What_lies_beyond_a_limit_is_left_out_unless_a_step_calculates()
    {
        var (person, draft) = await BeginAsync(Good + "1;A;;0,10;;;;\n");
        await PriceAsync(draft, field => field with { Minimum = 0.5m });
        var place = new BenchPlace(BenchStation.Fields, "price");
        var advice = (await FoundAsync())[0];
        Assert.Equal(new DropWhen(new Condition("price", Comparison.IsLess, "0,5")), advice.Rule);
        await app.ChangeAsync(person, draft, content => advice.Apply(content, "price"));
        var after = await app.CountedAsync(person, draft, place);
        Assert.Equal((2, 0, 1), (after.Count.Tally!.Good, after.Count.Tally.HeldBack, after.Count.Tally.Dropped));
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content with { Profile = content.Profile with { RowRules = [] } }, "price", new Calculate(Calculation.DividedBy, 10), out _));
        Assert.All(await FoundAsync(), one => Assert.Null(one.Rule));

        // of a saved rule it counts what is in it
        await WithSavedAsync(new Calculate(Calculation.DividedBy, 10));
        Assert.All(await FoundAsync(), one => Assert.Null(one.Rule));
        await WithSavedAsync(new ReadNumber(NumberStyle.German));
        Assert.Equal(advice.Rule, (await FoundAsync())[0].Rule);

        async Task WithSavedAsync(Step step)
        {
            var saved = await app.WithDbAsync(async db =>
            {
                var name = step.GetType().Name + draft;
                var rule = db.Rules.Add(new SavedRule { Name = name, NameKey = name.ToUpperInvariant(), Content = new RuleContent([step]) }).Entity;
                await db.SaveChangesAsync();
                return rule.Key;
            });
            await app.ChangeAsync(person, draft, content => content with { Profile = content.Profile with { Fields = [.. content.Profile.Fields.Select(one => one.FieldId == "price" ? one with { Steps = [new SavedSteps(saved)] } : one)] } });
        }

        async Task<IReadOnlyList<Advice>> FoundAsync() => Assert.Single((await app.CountedAsync(person, draft, place)).Field!.Findings, one => one.Finding.Code == ProblemCode.BelowMinimum).Advice;
    }

    /// <summary>An empty price would be the next error where a price has to be there.</summary>
    [DbFact]
    public async Task What_only_puts_another_error_in_its_place_is_not_offered()
    {
        var (person, draft) = await BeginAsync(Good + "1;A;;auf Anfrage;;;;\n");
        await PriceAsync(draft, field => field with { Required = true });
        var found = Assert.Single((await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "price"))).Field!.Findings, one => one.Finding.Code == ProblemCode.NotANumber);
        Assert.Equal(["DropWhen"], found.Advice.Select(Name));
    }

    /// <summary>An article that is wrong already does not get a second error either: whoever solves the first one has not asked for it.</summary>
    [DbFact]
    public async Task What_gives_another_article_a_new_error_is_not_offered()
    {
        var (person, draft) = await BeginAsync("1;A;;1,249.50;;;;\n2;B;;0,10;;;;\n");
        await PriceAsync(draft, field => field with { Minimum = 0.5m });
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "price", new ReadNumber(NumberStyle.German), out _));
        var found = Assert.Single((await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "price"))).Field!.Findings, one => one.Finding.Code == ProblemCode.EnglishNumber);
        Assert.DoesNotContain(found.Advice, advice => advice.Solves && advice.Step is ReadNumber);
    }

    /// <summary>The number of an article may stand in another column when this one is empty.</summary>
    [DbFact]
    public async Task A_rule_for_an_empty_column_is_not_offered_when_a_second_one_fills_the_field()
    {
        var (person, draft) = await BeginAsync(Good + ";A;4006381333931;1,00;;;;ja\n");
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "sku", new WhenEmptyColumn("weight"), out _));
        Assert.All(Assert.Single((await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "sku"))).Field!.Findings).Advice, advice => Assert.Null(advice.Rule));
    }

    [DbFact]
    public async Task A_number_that_can_be_two_gets_a_button_for_each()
    {
        var (person, draft) = await BeginAsync("1;A;;1,125;;;;\n2;B;;2,250;;;;\n");

        var view = await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "price"));
        var unsure = view.Field!.Findings.FirstOrDefault(one => one.Finding.Code == ProblemCode.NumberUnsure);
        Assert.NotNull(unsure);
        Assert.Equal(["1,13", "1125"], unsure.Advice.Select(advice => string.Create(CultureInfo.GetCultureInfo("de-DE"), $"{advice.Meaning!.Value.Number}")));
    }

    /// <summary>A step that is there already is changed and gets none beside it that undoes it.</summary>
    [DbFact]
    public async Task A_step_that_reads_the_wrong_way_is_put_right()
    {
        var (person, draft) = await BeginAsync("1;A;;1,249.50;;;;\n2;B;;2,249.50;;;;\n");
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "price", new ReadNumber(NumberStyle.German), out _));
        var found = Assert.Single((await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "price"))).Field!.Findings, one => one.Finding.Blocks);
        Assert.Equal((ProblemCode.EnglishNumber, "ReadNumber"), (found.Finding.Code, Name(found.Advice[0])));
        await app.ChangeAsync(person, draft, content => found.Advice[0].Apply(content, "price"));
        var after = await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "price"));
        Assert.Equal([new ReadNumber(NumberStyle.English)], ProfileEdit.StepsOf(after.Content, "price"));
        Assert.Equal((2, 0), (after.Count.Tally!.Good, after.Count.Tally.HeldBack));
    }

    [DbFact]
    public async Task A_step_that_fails_can_be_opened_when_nothing_else_helps()
    {
        var (person, draft) = await BeginAsync(Good + string.Concat("abcdefgh".Select((word, at) => $"{at};A;;{word};;;;\n")));
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "price", new Calculate(Calculation.DividedBy, 10), out _));
        var found = Assert.Single((await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "price"))).Field!.Findings, one => one.Finding.Blocks);
        var advice = Assert.Single(found.Advice);
        Assert.Equal((new Calculate(Calculation.DividedBy, 10), false), (advice.Step, advice.Solves));
        Assert.NotNull(advice.At);
    }

    /// <summary>Read the English way the one price would be right, and all the others wrong.</summary>
    [DbFact]
    public async Task What_would_change_another_article_is_not_offered()
    {
        var (person, draft) = await BeginAsync("1;A;;1.249,00;;;;\n2;B;;2.300,50;;;;\n3;C;;3.100,00;;;;\n4;D;;12.50;;;;\n");
        var found = Assert.Single((await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, "price"))).Field!.Findings, one => one.Finding.Blocks);
        Assert.Equal(ProblemCode.EnglishNumber, found.Finding.Code);
        Assert.DoesNotContain(found.Advice, advice => advice.Solves && advice.Step is ReadNumber);
    }

    /// <summary>Asks something else of the price.</summary>
    private Task<int> PriceAsync(long draft, Func<TargetField, TargetField> change) => app.WithDbAsync(async db =>
    {
        var key = db.Drafts.Single(x => x.Id == draft).Content.Target;
        var target = db.Targets.Single(x => x.Key == key);
        target.Fields = target.Fields with { Rows = [.. target.Fields.Rows.Select(row => row.Field.Id == "price" ? row with { Field = change(row.Field) } : row)] };
        return await db.SaveChangesAsync();
    });

    private static string Name(Advice advice) => advice.Rule?.GetType().Name ?? (advice.Step is null ? advice.Place.ToString()
        : string.Join(',', advice.More.Prepend(advice.Step).Select(step => step.GetType().Name).Distinct()) + (advice.Solves ? "" : "?"));

    /// <summary>A profile for a list with every type of field. Only the number has to be there.</summary>
    private async Task<(Person Person, long Draft)> BeginAsync(string rows)
    {
        var person = await app.AddPersonAsync("Solver" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var target = await app.TargetAsync(new CsvFormat());
        await app.WithDbAsync(async db =>
        {
            var one = db.Targets.Single(x => x.Key == target);
            one.Fields = one.Fields with { Rows = [.. one.Fields.Rows.Select(row => row with { Field = row.Field with { Required = row.Field.Id == "sku" } })] };
            return await db.SaveChangesAsync();
        });
        return (person, await app.BeginAsync(person, target, "Falkner " + person.Id, "sku;name;gtin;price;weight;pack;since;active\n" + rows));
    }
}
