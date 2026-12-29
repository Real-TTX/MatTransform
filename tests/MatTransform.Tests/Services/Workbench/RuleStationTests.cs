using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Services.Workbench;

/// <summary>The stations for rows and for the result, trying a rule before it is there, and keeping things as a rule.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RuleStationTests(TestApp app) : IClassFixture<TestApp>
{
    private const string List = "sku;name;gtin;price;weight;pack;since;active\n1;Hammer;;1,00;1;;;ja\n2;Zange;;2,00;;;;ja\n1;Hammer neu;;3,00;;;;nein\n3;Feile;;;2;;;ja\n1;Hammer alt;;x;;;;ja\n";
    private static readonly BenchPlace Rows = new(BenchStation.Rows), Result = new(BenchStation.Result);
    private static readonly DropWhen NoPrice = new(new Condition("price", Comparison.IsEmpty));
    private static readonly DropRepeated Twice = new("sku", Occurrence.Last);

    [DbFact]
    public async Task The_stations_show_what_each_rule_does()
    {
        var (person, draft) = await BeginAsync();
        await AddAsync(person, draft, RuleStage.Rows, NoPrice);
        await AddAsync(person, draft, RuleStage.Rows, new FillFromAbove("weight"));
        await AddAsync(person, draft, RuleStage.Result, Twice);
        var view = await app.CountedAsync(person, draft, Rows);
        var part = view.RowRules!;
        Assert.Equal([(nameof(FillFromAbove), 3), (nameof(DropWhen), 1)], part.Rules.Select(rule => (rule.Rule.GetType().Name, rule.Tally!.Rows)));
        Assert.Equal(["sku", "name", "price", "weight"], part.Columns.Take(4).Select(column => column.Name)); // which article it is, then what the rules speak of
        Assert.Equal([5], part.Rows.Where(row => row.Left is not null).Select(row => row.Number));
        Assert.Equal((new RulePlace(Stage.Rows, 1), true), (part.Rows.Single(row => row.Number == 5).Left, part.Rows.Single(row => row.Number == 3).Cells[3].IsNew));

        part = (await app.CountedAsync(person, draft, Result)).RowRules!;
        Assert.DoesNotContain(part.Rows, row => row.Number == 5); // it never comes here
        Assert.Equal([2], part.Rows.Where(row => row.Left is not null).Select(row => row.Number));
        Assert.Contains(part.Rows.Single(row => row.Number == 6).Cells, cell => cell.Problem is { Code: ProblemCode.NotANumber });
        Assert.Equal((5, 2, 1, 2), (view.Count.Tally!.Read, view.Count.Tally.Good, view.Count.Tally.HeldBack, view.Count.Tally.Dropped));
    }

    [DbFact]
    public async Task A_rule_is_tried_before_it_is_there()
    {
        var (person, draft) = await BeginAsync();
        await AddAsync(person, draft, RuleStage.Rows, NoPrice);
        var tried = (await TryAsync(RuleStage.Result, Twice))!;
        Assert.Equal((RuleEffect.Drops, 4, true, 1, 1), (tried.Rule.Effect(), tried.Done.Reached, tried.AreAll, tried.Done.Rows, tried.Done.Ignored)); // the row with an error takes nobody's place
        Assert.Equal((2, "Hammer", "1", null), (Assert.Single(tried.Lines).Number, tried.Lines[0].Title.AsText(), tried.Lines[0].Before[0].AsText(), tried.Lines[0].After));
        tried = (await TryAsync(RuleStage.Rows, new FillFromAbove("weight")))!;
        Assert.Equal((RuleEffect.Changes, 3, 3), (tried.Rule.Effect(), tried.Done.Rows, tried.Lines[0].Number));
        Assert.Equal((Value.Empty, "1"), (tried.Lines[0].Before[0], tried.Lines[0].After![0].AsText()));
        tried = (await TryAsync(RuleStage.Rows, new KeepWhen(new Condition("active", Comparison.Is, "ja"))))!;
        Assert.Equal((RuleEffect.Keeps, 1, 4), (tried.Rule.Effect(), tried.Done.Rows, tried.Done.Reached));
        tried = (await TryAsync(RuleStage.Rows, new DropWhen(new Condition("price", Comparison.IsGreater, "2"))))!;
        Assert.Equal((1, 1), (tried.Done.Rows, tried.Unsure)); // "x" cannot be compared
        Assert.Equal([NoPrice], (await app.CountedAsync(person, draft, Rows)).Content.Profile.RowRules); // nothing is stored

        Task<TriedRule?> TryAsync(RuleStage stage, RowRule rule) => app.BenchAsync(service => service.TryRuleAsync(person, draft, stage, (content, _) => (RuleEdit.Add(content, stage, rule, out var at), at)));
    }

    [DbFact]
    public async Task What_a_rule_lacks_stands_at_the_rule_and_stops_the_files()
    {
        var (person, draft) = await BeginAsync();
        await AddAsync(person, draft, RuleStage.Rows, new DropWhen(new Condition("Rabatt", Comparison.IsEmpty)));
        await AddAsync(person, draft, RuleStage.Result, new SavedRowRule("gone"));
        var view = await app.CountedAsync(person, draft, Rows);
        Assert.Equal(RuleFault.ColumnMissing, RuleFaultOf(view));
        Assert.Equal([CheckCode.ColumnsMissing, CheckCode.RulesMissing], (await app.OutputAsync(person, draft)).Output!.Reasons.Where(reason => reason.Blocks).Select(reason => reason.Code));
        Assert.Equal(RuleFault.RuleGone, RuleFaultOf(await app.CountedAsync(person, draft, Result)));

        static RuleFault RuleFaultOf(BenchView view) => Assert.Single(Assert.Single(view.RowRules!.Rules).Lacks).Fault;
    }

    [DbFact]
    public async Task A_rule_is_kept_and_the_profile_uses_it_from_there()
    {
        var (person, draft) = await BeginAsync();
        await AddAsync(person, draft, RuleStage.Result, Twice);
        var before = (await app.CountedAsync(person, draft, Result)).Count.Tally!;
        var name = "Doppelte " + person.Id;
        await app.BenchAsync(service => service.KeepRuleAsync(person, draft, 2, RuleStage.Result, StepKeys.Of([Twice])[0], name));
        var rule = await RuleAsync(name);
        Assert.Equal((RuleStage.Result, Twice), (rule.Stage, rule.Content.Row));
        var view = await app.CountedAsync(person, draft, Result);
        Assert.Equal(view.Draft.TargetId, rule.TargetId);
        Assert.Equal([new SavedRowRule(rule.Key)], view.Content.Profile.ResultRules);
        Assert.Equal((before.Good, before.Dropped), (view.Count.Tally!.Good, view.Count.Tally.Dropped));
        Assert.Contains(await app.LogAsync(), line => line.Action == LogAction.RuleAdded && line.Values.Contains(name));

        await AddAsync(person, draft, RuleStage.Rows, NoPrice);
        var refused = await Assert.ThrowsAsync<RuleException>(() => app.BenchAsync(service => service.KeepRuleAsync(person, draft, 4, RuleStage.Rows, StepKeys.Of([NoPrice])[0], name.ToUpperInvariant())));
        Assert.Equal("Rule.NameTaken", refused.Key);
        Assert.Equal([NoPrice], (await app.CountedAsync(person, draft, Rows)).Content.Profile.RowRules);
        await Assert.ThrowsAsync<ConflictException>(() => app.BenchAsync(service => service.KeepRuleAsync(person, draft, 1, RuleStage.Rows, StepKeys.Of([NoPrice])[0], "Zu spät " + person.Id)));
        Assert.False(await app.WithDbAsync(db => db.Rules.AnyAsync(x => x.Name == "Zu spät " + person.Id))); // neither the rule nor the profile
    }

    [DbFact]
    public async Task Steps_of_a_field_are_kept_with_values_to_try_them()
    {
        var (person, draft) = await BeginAsync();
        await app.ChangeAsync(person, draft, content => ProfileEdit.AddStep(ProfileEdit.AddStep(content, "price", new EmptyWhen("x"), out _), "price", new RoundTo(1), out _));
        var before = (await app.OutputAsync(person, draft)).Count.Tally!;
        await app.BenchAsync(service => service.KeepStepsAsync(person, draft, 2, "price", "Preise " + person.Id));
        var rule = await RuleAsync("Preise " + person.Id);
        Assert.Equal([new EmptyWhen("x"), new RoundTo(1)], rule.Content.Steps);
        Assert.Equal("1,00\n2,00\n3,00", rule.TestValues);
        var view = await app.OutputAsync(person, draft);
        Assert.Equal([new SavedSteps(rule.Key)], ProfileEdit.StepsOf(view.Content, "price"));
        Assert.Equal((before.Good, before.HeldBack), (view.Count.Tally!.Good, view.Count.Tally.HeldBack));
    }

    [DbFact]
    public async Task Only_who_may_edit_tries_or_keeps_a_rule()
    {
        var (_, draft) = await BeginAsync();
        var viewer = await app.AddPersonAsync("Watcher", AppRole.Checker);
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BenchAsync(service => service.TryRuleAsync(viewer, draft, RuleStage.Rows, (content, _) => (content, 0))));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BenchAsync(service => service.KeepStepsAsync(viewer, draft, 1, "price", "x")));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.BenchAsync(service => service.KeepRuleAsync(viewer, draft, 1, RuleStage.Rows, "x", "x")));
    }

    private Task AddAsync(Person person, long draft, RuleStage stage, RowRule rule) => app.ChangeAsync(person, draft, content => RuleEdit.Add(content, stage, rule, out _));

    private Task<SavedRule> RuleAsync(string name) => app.WithDbAsync(db => db.Rules.AsNoTracking().SingleAsync(x => x.Name == name));

    private async Task<(Person Person, long Draft)> BeginAsync()
    {
        var person = await app.AddPersonAsync("Ruler" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        return (person, await app.BeginAsync(person, await app.TargetAsync(new CsvFormat()), "Pellin " + person.Id, List));
    }
}
