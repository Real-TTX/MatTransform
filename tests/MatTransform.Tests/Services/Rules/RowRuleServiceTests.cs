using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Rules;
using MatTransform.Infrastructure.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Rules;

/// <summary>Saved rules for whole rows: what they work on, who uses them, and what they do with the last deliveries.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RowRuleServiceTests(TestApp app) : IClassFixture<TestApp>
{
    private const string List = "sku;name;gtin;price;weight;pack;since;active\n1;Hammer;;1,00;;;;\n1;Hammer;;2,00;;;;\n2;Zange;;x;;;;\n";
    private static readonly RowRule Twice = new DropRepeated("sku", Occurrence.First);

    [DbFact]
    public async Task A_rule_for_the_result_belongs_to_a_target()
    {
        var (person, target, _) = await BeginAsync();
        var line = Assert.Single(await RulesAsync(rules => rules.ListAsync(person)), line => line.Name == "Doppelte " + person.Id);
        Assert.Equal((RuleStage.Result, 0, target.Name, Twice), (line.Stage, line.Steps, line.Target, line.Rule));
        Assert.Equal("Rule.TargetMissing", await RefusedAsync(person, Input("Ohne Ziel " + person.Id, Twice)));
        Assert.Equal("Rule.FieldMissing", await RefusedAsync(person, Input("Falsch " + person.Id, new DropRepeated("nothing", Occurrence.First), target.Id)));
    }

    [DbFact]
    public async Task What_it_works_on_stays_while_somebody_uses_it()
    {
        var (person, target, rule) = await BeginAsync();
        var draft = await app.BeginAsync(person, target.Key, "Falkner " + person.Id, List);
        await app.ChangeAsync(person, draft, content => RuleEdit.Add(content, RuleStage.Result, new SavedRowRule(rule.Key), out _));
        var view = await RulesAsync(rules => rules.GetAsync(person, rule.Id));
        Assert.Equal(["Falkner " + person.Id], view.Uses); // a draft counts too
        var key = await app.TargetAsync(new CsvFormat());
        var other = await app.WithDbAsync(db => db.Targets.Where(x => x.Key == key).Select(x => x.Id).SingleAsync());
        foreach (var input in new[] { Input(rule.Name, Twice, other), new RuleInput(rule.Name, RuleStage.Rows, null, new RuleContent(null, Twice), null) })
        {
            var refused = await Assert.ThrowsAsync<RuleException>(() => RulesAsync(rules => rules.SaveAsync(person, rule.Id, input with { Version = view.Version })));
            Assert.Equal(("Rule.RuleInUse", "Falkner " + person.Id), (refused.Key, refused.Values[0]));
        }

        Assert.Equal(1, await RulesAsync(rules => rules.SaveAsync(person, rule.Id, Input(rule.Name, new DropRepeated("sku", Occurrence.Last), target.Id) with { Version = view.Version })));
        var bench = await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Result));
        Assert.Equal(2, Assert.Single(bench.RowRules!.Rows, row => row.Left is not null).Number); // the profile has the new rule at once
        await Assert.ThrowsAsync<ConflictException>(() => RulesAsync(rules => rules.SaveAsync(person, rule.Id, Input(rule.Name, Twice, target.Id) with { Version = view.Version })));
    }

    [DbFact]
    public async Task What_a_rule_needs_is_not_deleted()
    {
        var (person, target, rule) = await BeginAsync();
        var draft = await app.BeginAsync(person, target.Key, "Pellin " + person.Id, List);
        await app.ChangeAsync(person, draft, content => RuleEdit.Add(RuleEdit.Add(content, RuleStage.Result, new SavedRowRule(rule.Key), out _), RuleStage.Result, new DropWhen(new Condition("weight", Comparison.IsLess, "0")), out _));
        await RefusedAsync("Rule.RuleInUse", "Pellin " + person.Id, () => RulesAsync(rules => rules.DeleteAsync(person, rule.Id)));
        await RefusedAsync("Rule.TargetInUse", "Pellin " + person.Id, () => TargetsAsync(targets => targets.DeleteAsync(person, target.Id)));
        await RefusedAsync("Rule.FieldInRules", rule.Name, () => DeleteFieldAsync("sku"));
        await RefusedAsync("Rule.FieldInRules", "Pellin " + person.Id, () => DeleteFieldAsync("weight"));
        await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == draft).ExecuteDeleteAsync());
        await RefusedAsync("Rule.TargetInRules", rule.Name, () => TargetsAsync(targets => targets.DeleteAsync(person, target.Id)));
        await RulesAsync(rules => rules.DeleteAsync(person, rule.Id));
        Assert.Equal(target.Name, await TargetsAsync(targets => targets.DeleteAsync(person, target.Id)));

        async Task<string> DeleteFieldAsync(string field)
        {
            var seen = (await TargetsAsync(targets => targets.GetAsync(person, target.Id))).Parts.SeenField(field);
            return await TargetsAsync(targets => targets.DeleteFieldAsync(person, target.Id, field, seen));
        }

        static async Task RefusedAsync(string key, string name, Func<Task> work)
        {
            var refused = await Assert.ThrowsAsync<RuleException>(work);
            Assert.Equal((key, name), (refused.Key, refused.Values[0]));
        }
    }

    [DbFact]
    public async Task A_rule_is_tried_with_the_last_deliveries()
    {
        var (person, target, _) = await BeginAsync();
        var none = await TryAsync(RuleStage.Result, target.Id, Twice);
        Assert.Equal((0, null, null), (none.Lists.Count, none.Chosen, none.Tried));
        var saved = await app.PutOutAsync(person, target.Key, "Tannhof " + person.Id, List);
        var tried = await TryAsync(RuleStage.Result, target.Id, Twice);
        Assert.Equal((saved.Delivery, 3, 1), (tried.Chosen, tried.Tried!.Done.Reached, tried.Tried.Done.Rows));
        Assert.Equal(3, Assert.Single(tried.Tried.Lines).Number);

        var loose = await app.ReadAsync(person, "lose.csv", "Nr;Text\n1;a\n2;\n"u8.ToArray());
        tried = await TryAsync(RuleStage.Rows, null, new DropWhen(new Condition("Text", Comparison.IsEmpty)));
        Assert.Equal((loose.Id, 2, 1), (tried.Chosen, tried.Tried!.Done.Reached, tried.Tried.Done.Rows)); // the newest one, though it has no profile
        Assert.Equal(["Nr", "Text"], tried.Columns);
        tried = await TryAsync(RuleStage.Rows, null, new DropWhen(new Condition("weight", Comparison.IsEmpty)));
        Assert.Equal((saved.Delivery, 3), (tried.Chosen, tried.Tried!.Done.Rows)); // the newest one that has the column
        tried = await TryAsync(RuleStage.Rows, null, new DropWhen(new Condition("weight", Comparison.IsEmpty)), loose.Id);
        Assert.Equal((loose.Id, "weight", 0), (tried.Chosen, tried.Tried!.Missing, tried.Tried.Done.Reached));
        await Assert.ThrowsAsync<ForbiddenException>(async () => await TryAsync(RuleStage.Rows, null, null, null, await app.AddPersonAsync("Looks" + person.Id, AppRole.Checker)));

        Task<RuleTrial> TryAsync(RuleStage stage, long? to, RowRule? rule, long? delivery = null, Person? who = null) =>
            app.WithAsync(sp => sp.GetRequiredService<RuleTrialService>().RunAsync(who ?? person, stage, to, rule, delivery));
    }

    private static RuleInput Input(string name, RowRule rule, long? target = null) => new(name, RuleStage.Result, null, new RuleContent(null, rule), null, 0, target);

    private async Task<string> RefusedAsync(Person person, RuleInput input) => (await Assert.ThrowsAsync<RuleException>(() => RulesAsync(rules => rules.SaveAsync(person, null, input)))).Key;

    private Task<T> RulesAsync<T>(Func<RuleService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<RuleService>()));

    private Task<T> TargetsAsync<T>(Func<TargetService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<TargetService>()));

    /// <summary>An editor, a target, and a rule for its articles.</summary>
    private async Task<(Person Person, Target Target, SavedRule Rule)> BeginAsync()
    {
        var person = await app.AddPersonAsync("Rows" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var key = await app.TargetAsync(new CsvFormat());
        var target = await app.WithDbAsync(db => db.Targets.AsNoTracking().SingleAsync(x => x.Key == key));
        await RulesAsync(rules => rules.SaveAsync(person, null, Input("Doppelte " + person.Id, Twice, target.Id)));
        return (person, target, await app.WithDbAsync(db => db.Rules.AsNoTracking().SingleAsync(x => x.Name == "Doppelte " + person.Id)));
    }
}
