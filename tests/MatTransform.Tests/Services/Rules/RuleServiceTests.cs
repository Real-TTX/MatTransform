using MatTransform.Core.Accounts;
using MatTransform.Core.Documents;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Rules;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Rules;

[Collection(DatabaseCollection.Name)]
public sealed class RuleServiceTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly RuleContent Tidy = new([new TidySpaces(), new RemoveText("€")]);

    [DbFact]
    public async Task A_rule_is_saved_and_found_again()
    {
        var editor = await EditorAsync("Saves");
        await SaveAsync(editor, null, new RuleInput(" Preis aufräumen ", RuleStage.Field, "Für alle", Tidy, " 1,50 €\n\nabc"));
        var line = Assert.Single(await RulesAsync(rules => rules.ListAsync(editor)), line => line.Name == "Preis aufräumen");
        Assert.Equal((RuleStage.Field, 2), (line.Stage, line.Steps));
        var rule = await GetAsync(editor, line.Id);
        Assert.Equal(("Für alle", " 1,50 €\n\nabc", EngineJson.Write(Tidy)), (rule.Description, rule.TestValues, EngineJson.Write(rule.Content)));
        Assert.Equal("Rule.NameTaken", (await Assert.ThrowsAsync<RuleException>(() => SaveAsync(editor, null, new RuleInput("PREIS aufräumen", RuleStage.Field, null, Tidy, null)))).Key);
        Assert.Equal("Rule.RuleName", (await Assert.ThrowsAsync<RuleException>(() => SaveAsync(editor, null, new RuleInput(" ", RuleStage.Field, null, Tidy, null)))).Key);
        Assert.Equal("Rule.NoSteps", (await Assert.ThrowsAsync<RuleException>(() => SaveAsync(editor, null, new RuleInput("Leer", RuleStage.Field, null, new RuleContent([]), null)))).Key);
    }

    [DbFact]
    public async Task Of_two_people_with_the_same_rule_the_second_one_is_told()
    {
        var editor = await EditorAsync("Both");
        var rule = await MakeAsync(editor, "Zu zweit", Tidy);
        await SaveAsync(editor, rule.Id, Input(rule) with { Description = "Eins" });
        await Assert.ThrowsAsync<ConflictException>(() => SaveAsync(editor, rule.Id, Input(rule) with { Description = "Zwei" }));
        Assert.Equal("Eins", (await GetAsync(editor, rule.Id)).Description);
    }

    [DbFact]
    public async Task A_rule_that_is_in_use_names_who_uses_it()
    {
        var editor = await EditorAsync("Uses");
        var rule = await MakeAsync(editor, "Baustein", Tidy);
        var key = await app.WithDbAsync(db => db.Rules.Where(x => x.Id == rule.Id).Select(x => x.Key).SingleAsync());
        await app.WithDbAsync(db =>
        {
            db.Rules.AddRange(new[] { "Zuerst", "Danach" }.Select(name => new SavedRule { Name = name, NameKey = name, Content = new RuleContent([new SavedSteps(key)]) }));
            return db.SaveChangesAsync();
        });
        var refused = await Assert.ThrowsAsync<RuleException>(() => RulesAsync(rules => rules.DeleteAsync(editor, rule.Id)));
        Assert.Equal(("Rule.RuleInUse", "Danach, Zuerst"), (refused.Key, refused.Values[0]));
        await app.WithDbAsync(db => db.Rules.Where(x => x.Name == "Zuerst" || x.Name == "Danach").ExecuteDeleteAsync());
        Assert.Equal("Baustein", await RulesAsync(rules => rules.DeleteAsync(editor, rule.Id)));
        await Assert.ThrowsAsync<NotFoundException>(() => GetAsync(editor, rule.Id));
    }

    [DbFact]
    public async Task Only_who_may_edit_changes_or_tries_a_rule()
    {
        var (editor, viewer) = (await EditorAsync("Was"), await app.AddPersonAsync("Watches", AppRole.Checker));
        var rule = await MakeAsync(editor, "Rechte", Tidy);
        Assert.Contains(await RulesAsync(rules => rules.ListAsync(viewer)), line => line.Id == rule.Id);
        await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(viewer, rule.Id, Input(rule)));
        await Assert.ThrowsAsync<ForbiddenException>(() => RulesAsync(rules => rules.DeleteAsync(viewer, rule.Id)));
        Assert.Throws<ForbiddenException>(() => RuleService.Probe(viewer, RuleStage.Field, Tidy, "x"));
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == editor.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Viewer)));
        await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(editor, rule.Id, Input(rule)));
    }

    [DbFact]
    public async Task Steps_are_tried_before_they_are_saved()
    {
        var editor = await EditorAsync("Tries");
        var probed = RuleService.Probe(editor, RuleStage.Field, new RuleContent([new RemoveText("€"), new ReadNumber(NumberStyle.German)]), "1,50 €\n\n3 €");
        Assert.Equal(["1,5", "leer", "3"], probed.Select(value => EngineText.Of("de", value.After.Value)));
        Assert.Equal("x", RuleService.Probe(editor, RuleStage.Field, new RuleContent([]), "x")[0].After.Value.AsText());
        Assert.Equal("Rule.NotForAll", Assert.Throws<RuleException>(() => RuleService.Probe(editor, RuleStage.Shared, new RuleContent([new RoundTo(2)]), "x")).Key);
    }

    private static RuleInput Input(RuleView rule) => new(rule.Name, rule.Stage, rule.Description, rule.Content, rule.TestValues, rule.Version);

    private Task<Person> EditorAsync(string name) => app.AddPersonAsync(name, AppRole.Editor);

    private async Task<RuleView> MakeAsync(Person who, string name, RuleContent content)
    {
        await SaveAsync(who, null, new RuleInput(name, RuleStage.Field, null, content, null));
        return await GetAsync(who, await app.WithDbAsync(db => db.Rules.Where(x => x.Name == name).Select(x => x.Id).SingleAsync()));
    }

    private Task SaveAsync(Person who, long? id, RuleInput input) => app.WithAsync(sp => sp.GetRequiredService<RuleService>().SaveAsync(who, id, input));

    private Task<RuleView> GetAsync(Person who, long id) => RulesAsync(rules => rules.GetAsync(who, id));

    private Task<T> RulesAsync<T>(Func<RuleService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<RuleService>()));
}
