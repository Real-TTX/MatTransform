using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Services.Workbench;

/// <summary>A button that solves something is offered after a look at a few rows, and stored only when it is right for all of them.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SolvingTests(TestApp app) : IClassFixture<TestApp>
{
    /// <summary>The rows from 301 to 400 have another price: far behind everything that a first look sees.</summary>
    private static string List(string price, string far, params (int Row, string Price)[] others) =>
        string.Concat(Enumerable.Range(1, 400).Select(row => $"{row};A;;{others.Where(one => one.Row == row).Select(one => one.Price).FirstOrDefault() ?? (row > 300 ? far : price)};;;;\n"));

    /// <summary>A step empties the 0, so an article with it goes out without a price. The column still says 0, and that is less than the limit.</summary>
    [DbFact]
    public async Task A_limit_is_no_rule_for_the_column_when_a_step_empties_some_of_it()
    {
        var (person, draft) = await app.BeginEveryAsync(List("5,00", "0", (5, "0,50")));
        await app.PriceAsync(draft, field => field with { Minimum = 1 });
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "price", new EmptyWhen("0"), out _));
        var found = await app.FoundAsync(person, draft, "price", ProblemCode.BelowMinimum);
        Assert.Equal((1, "Target"), (found.Finding.Rows, found.Names()));

        // whoever presses it all the same changes nothing
        var result = await SolveAsync(person, draft, found.Finding, new Advice(AdvicePlace.Step) { Rule = new DropWhen(new Condition("price", Comparison.IsLess, "1")) });
        Assert.Equal(new SolutionResult(100, SolutionFault.OthersLeftOut), result);
        Assert.Equal((399, 1, 0), await NumbersAsync(person, draft));
    }

    [DbTheory]
    [InlineData("12.50", "1.249,00", ProblemCode.EnglishNumber, SolutionFault.OthersWrong)]
    [InlineData("12.50", "9.90", ProblemCode.EnglishNumber, null)]
    public async Task A_step_counts_all_rows_before_it_is_stored(string wrong, string far, ProblemCode code, SolutionFault? fault)
    {
        var (person, draft) = await app.BeginEveryAsync(List("5,00", far, (5, wrong)));
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "price", new ReadNumber(NumberStyle.German), out _));
        await app.ChangeAsync(person, draft, content => content with { Profile = content.Profile with { Fields = [.. content.Profile.Fields.Select(one => one.FieldId == "price" ? one with { Steps = [new ReplaceText("5,00", "5"), .. one.Steps] } : one)] } });
        var found = await app.FoundAsync(person, draft, "price", code);
        var before = await NumbersAsync(person, draft);
        var reads = new Advice(AdvicePlace.Step, new ReadNumber(NumberStyle.English), StepKeys.Of([new ReadNumber(NumberStyle.German)])[0]);
        Assert.Equal(fault is null, found.Advice.Any(advice => advice.Solves && advice.Step is ReadNumber)); // a spelling that is known from the count is tried already
        var result = await SolveAsync(person, draft, found.Finding, reads);
        Assert.Equal((fault is null ? found.Finding.Rows : 100, fault), (result.Rows, result.Fault));
        Assert.Equal(fault is null ? (400, 0, 0) : before, await NumbersAsync(person, draft));
    }

    /// <summary>The rows far below have the finding too, only not from an empty cell.</summary>
    [DbFact]
    public async Task What_a_step_has_emptied_is_seen_in_the_result_and_not_in_the_column()
    {
        var (person, draft) = await app.BeginEveryAsync(List("5,00", "-", (5, ""), (6, "")));
        await app.PriceAsync(draft, field => field with { Required = true });
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "price", new EmptyWhen("-"), out _));
        var found = await app.FoundAsync(person, draft, "price", ProblemCode.Missing);
        Assert.Equal((102, true, RuleStage.Result), (found.Finding.Rows, found.Advice[0].Solves, found.Advice[0].Stage));
        Assert.Equal(new SolutionResult(100, SolutionFault.NotSolved), await SolveAsync(person, draft, found.Finding, new Advice(AdvicePlace.Step) { Rule = new DropWhen(new Condition("price", Comparison.IsEmpty)) }));
        Assert.Equal(new SolutionResult(102), await SolveAsync(person, draft, found.Finding, found.Advice[0]));
        Assert.Equal((298, 0, 102), await NumbersAsync(person, draft));
    }

    /// <summary>An article without a price goes out. Whoever leaves such articles out must not lose one that waits for something else.</summary>
    [DbFact]
    public async Task Articles_without_a_price_are_left_out_only_when_no_other_row_goes_with_them()
    {
        var (person, draft) = await app.BeginEveryAsync(List("5,00", "5,00", (5, ""), (6, "")));
        var hint = await app.FoundAsync(person, draft, "price", ProblemCode.Missing);
        Assert.Equal((false, 2, "DropWhen"), (hint.Finding.Blocks, hint.Finding.Rows, hint.Names()));
        Assert.Equal(new SolutionResult(2), await SolveAsync(person, draft, hint.Finding, hint.Advice[0]));
        Assert.Equal((398, 0, 2), await NumbersAsync(person, draft));

        // here one of them has an error as well, too far below for a first look
        (person, draft) = await app.BeginEveryAsync(string.Concat(Enumerable.Range(1, 400).Select(row => $"{row};A;;{(row is > 20 and < 40 or 350 ? "" : "5,00")};;{(row == 350 ? "viele" : "1")};;\n")));
        hint = await app.FoundAsync(person, draft, "price", ProblemCode.Missing);
        Assert.Equal((19, "DropWhen"), (hint.Finding.Rows, hint.Names()));
        Assert.Equal(new SolutionResult(1, SolutionFault.OthersLeftOut), await SolveAsync(person, draft, hint.Finding, hint.Advice[0]));
        Assert.Equal((399, 1, 0), await NumbersAsync(person, draft));
    }

    [DbFact]
    public async Task Headings_are_counted_and_not_guessed_from_the_first_rows()
    {
        var headings = string.Concat(Enumerable.Range(1, 11).Select(at => $";Gruppe {at};;;;;;\n{at};A;;1,00;;;;\n"));
        var (person, draft) = await app.BeginEveryAsync(headings);
        var found = await app.FoundAsync(person, draft, "sku", ProblemCode.Missing);
        Assert.Equal((true, 11, 11), (found.IsHeading, found.Finding.Headings, found.Finding.Rows));

        (person, draft) = await app.BeginEveryAsync(headings + string.Concat(Enumerable.Range(1, 50).Select(at => $";Zange {at};4006381333931;9,90;1;1;;ja\n")));
        found = await app.FoundAsync(person, draft, "sku", ProblemCode.Missing);
        Assert.Equal((false, 11, 61), (found.IsHeading, found.Finding.Headings, found.Finding.Rows));
        Assert.Contains(found.Advice, advice => advice.Step is WhenEmpty);
    }

    [DbFact]
    public async Task The_button_says_what_the_first_number_is()
    {
        var (person, draft) = await app.BeginEveryAsync("1;A;;1,00;;ab 5 Stück auf Anfrage;;\n2;B;;1,00;;3;;\n");
        await app.ChangeAsync(person, draft, content => content with { Profile = content.Profile with { Fields = [.. content.Profile.Fields.Select(one => one with { Steps = [] })] } }); // without what was proposed
        var advice = (await app.FoundAsync(person, draft, "pack", ProblemCode.NotANumber)).Advice[0];
        Assert.Equal((new FirstNumber(), 5), (advice.Step, advice.Meaning!.Value.Number));
    }

    /// <summary>The trial makes a row of its own for every value, with the number of another article. A rule against duplicates would throw it out and spoil the trial.</summary>
    [DbTheory]
    [InlineData(RuleStage.Rows)]
    [InlineData(RuleStage.Result)]
    public async Task Rules_against_duplicates_do_not_hide_a_solution(RuleStage stage)
    {
        var (person, draft) = await app.BeginEveryAsync("1;A;;auf Anfrage;;;;\n2;B;;2,00;;;;\n");
        await app.ChangeAsync(person, draft, content => RuleEdit.Add(content, stage, new DropRepeated("sku", Occurrence.Last), out _));
        var found = await app.FoundAsync(person, draft, "price", ProblemCode.NotANumber);
        Assert.Equal("DropWhen|EmptyWhen", found.Names());
        foreach (var advice in found.Advice)
        {
            Assert.Equal(new SolutionResult(1), await SolveAsync(person, draft, found.Finding, advice));
            await UndoAsync(person, draft);
        }
    }

    /// <summary>Only the last row of the file cannot be read with the month first. It is not here, but its value is, and a row with it says that the step does not help.</summary>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_value_far_below_counts_although_a_rule_against_duplicates_is_there(bool hasWrong)
    {
        var (person, draft) = await app.BeginEveryAsync(string.Concat(Enumerable.Range(1, 300).Select(row => $"{row};A;;1,00;;;{(row < 20 ? "12/31/2026" : row < 48 ? $"2027-01-{row - 19:00}" : row == 300 && hasWrong ? "31/31/2026" : "")};\n")));
        await WithStepsAsync(person, draft, "since", new ReadDate(DateStyle.DayFirst));
        await app.ChangeAsync(person, draft, content => RuleEdit.Add(content, RuleStage.Rows, new DropRepeated("sku", Occurrence.First), out _));
        var found = await app.FoundAsync(person, draft, "since", ProblemCode.NotADate);
        Assert.Equal(!hasWrong, found.Advice.Any(advice => advice is { Solves: true, Step: ReadDate }));
    }

    /// <summary>The value stands behind a step. As a cell the step would make something else of it, so a row with it says nothing about the solution.</summary>
    [DbFact]
    public async Task A_value_that_no_cell_holds_does_not_hide_a_solution()
    {
        var (person, draft) = await app.BeginEveryAsync("1;A;;1,00;;;Jahresende;\n2;B;;2,00;;;;\n");
        await WithStepsAsync(person, draft, "since", new Translate([new WordPair("Jahresende", "12/31/2026"), new WordPair("12/31/2026", "31/12/2025")]), new ReadDate(DateStyle.DayFirst));
        var found = await app.FoundAsync(person, draft, "since", ProblemCode.NotADate);
        Assert.Equal("12/31/2026", Assert.Single(found.Finding.Values).Text);
        Assert.Contains(found.Advice, advice => advice is { Solves: true, Step: ReadDate { Style: DateStyle.MonthFirst } });
    }

    /// <summary>Only the most frequent words are known. One that is not among them would keep the error.</summary>
    [DbFact]
    public async Task Words_are_emptied_only_when_all_of_them_are_known()
    {
        const string Signs = "#+*!";
        var (person, draft) = await app.BeginEveryAsync(string.Concat(Enumerable.Range(0, 300).Select(row => $"{row};A;;{(row < 10 ? "auf Anfrage" : row == 299 ? "folgt" : $"5 Stk {Signs[row / 64 % 4]}{Signs[row / 16 % 4]}{Signs[row / 4 % 4]}{Signs[row % 4]}")};;;;\n")));
        await WithStepsAsync(person, draft, "price");
        var found = await app.FoundAsync(person, draft, "price", ProblemCode.NotANumber);
        Assert.True(found.Finding.HasMore);
        Assert.DoesNotContain(found.Advice, advice => advice.Solves);
    }

    [DbFact]
    public async Task A_change_can_be_taken_back_until_something_else_is_changed()
    {
        var (person, draft) = await app.BeginEveryAsync("1;A;;auf Anfrage;;;;\n2;B;;2,00;;;;\n");
        var before = (await app.OutputAsync(person, draft)).Content;
        var found = await app.FoundAsync(person, draft, "price", ProblemCode.NotANumber);
        await SolveAsync(person, draft, found.Finding, found.Advice[0]);
        await UndoAsync(person, draft);
        Assert.Equal(EngineJson.HashOf(before), EngineJson.HashOf((await app.OutputAsync(person, draft)).Content));

        await SolveAsync(person, draft, found.Finding, found.Advice[0]);
        var solved = (await app.OutputAsync(person, draft)).Draft.Revision;
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "name", new TidySpaces(), out _));
        await Assert.ThrowsAsync<ConflictException>(() => app.BenchAsync(service => service.UndoAsync(person, draft, solved)));
        await Assert.ThrowsAsync<ConflictException>(() => app.BenchAsync(service => service.UndoAsync(person, draft, solved + 5)));
        var other = await app.AddPersonAsync("Other" + person.Id, AppRole.Editor);
        Assert.Equal("Rule.UndoForgotten", (await Assert.ThrowsAsync<RuleException>(() => app.BenchAsync(service => service.UndoAsync(other, draft, solved + 1)))).Key); // the change was not theirs
        var after = (await app.OutputAsync(person, draft)).Content;
        Assert.Single(after.Profile.RowRules);
        Assert.Contains(new TidySpaces(), ProfileEdit.StepsOf(after, "name"));
    }

    [DbFact]
    public async Task Nothing_is_solved_on_top_of_a_change_that_nobody_has_seen()
    {
        var (person, draft) = await app.BeginEveryAsync("1;A;;auf Anfrage;;;;\n2;B;;2,00;;;;\n");
        var found = await app.FoundAsync(person, draft, "price", ProblemCode.NotANumber);
        var revision = (await app.OutputAsync(person, draft)).Draft.Revision;
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(content, "name", new TidySpaces(), out _));
        await Assert.ThrowsAsync<ConflictException>(() => app.BenchAsync(service => service.SolveAsync(person, draft, revision, found.Finding, found.Advice[0])));
        Assert.Empty((await app.OutputAsync(person, draft)).Content.Profile.RowRules);
    }

    private async Task<SolutionResult> SolveAsync(Person person, long draft, CountedFinding finding, Advice advice)
    {
        var revision = (await app.OutputAsync(person, draft)).Draft.Revision;
        return await app.BenchAsync(service => service.SolveAsync(person, draft, revision, finding, advice));
    }

    /// <summary>In place of the steps that were proposed.</summary>
    private Task WithStepsAsync(Person person, long draft, string field, params Step[] steps) =>
        app.ChangeAsync(person, draft, content => content with { Profile = content.Profile with { Fields = [.. content.Profile.Fields.Select(one => one.FieldId == field ? one with { Steps = steps } : one)] } });

    private async Task UndoAsync(Person person, long draft)
    {
        var revision = (await app.OutputAsync(person, draft)).Draft.Revision;
        await app.BenchAsync(service => service.UndoAsync(person, draft, revision));
    }

    private async Task<(int Good, int HeldBack, int Dropped)> NumbersAsync(Person person, long draft)
    {
        var tally = (await app.OutputAsync(person, draft)).Count.Tally!;
        return (tally.Good, tally.HeldBack, tally.Dropped);
    }
}
