using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Core.Seed;
using MatTransform.Core.Targets;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Targets;

/// <summary>An app whose database has the sample target.</summary>
public sealed class SampleApp(TestDatabases databases) : TestApp(databases)
{
    internal Person Editor { get; private set; } = null!;

    internal long Target { get; private set; }

    protected override async Task PrepareAsync()
    {
        Editor = await AddPersonAsync("Sample", AppRole.Editor);
        await WithAsync(sp => sp.GetRequiredService<SampleMaker>().MakeMissingAsync());
        Target = await WithDbAsync(db => db.Targets.Select(x => x.Id).SingleAsync());
    }
}

[Collection(DatabaseCollection.Name)]
public sealed class OutputServiceTests(SampleApp app) : IClassFixture<SampleApp>
{
    [DbFact]
    public async Task Whoever_opens_and_saves_an_output_changes_nothing()
    {
        foreach (var line in (await ViewAsync()).Outputs)
        {
            var before = await app.WithDbAsync(db => db.Outputs.AsNoTracking().SingleAsync(x => x.Id == line.Id));
            var form = await GetAsync(line.Id);
            await SaveAsync(line.Id, form.Input, form.Seen);
            var after = await app.WithDbAsync(db => db.Outputs.AsNoTracking().SingleAsync(x => x.Id == line.Id));
            Assert.Equal((before.Seen(), before.UpdateDate), (after.Seen(), after.UpdateDate));
        }
    }

    [DbFact]
    public async Task A_new_output_begins_with_three_fields_and_stands_at_the_end()
    {
        var form = await GetAsync(null);
        Assert.Equal(["sku", "name", "price_net"], form.Input.Fields);
        await SaveAsync(null, form.Input with { Name = "Newsletter" }, "");
        var last = (await ViewAsync()).Outputs[^1];
        Assert.Equal(("Newsletter", OutputKind.Csv, 3), (last.Name, last.Format, last.Fields));
        Assert.Equal("Rule.NameTaken", (await Assert.ThrowsAsync<RuleException>(() => SaveAsync(null, form.Input with { Name = "newsletter" }, ""))).Key);
        Assert.Equal("Rule.NameMissing", (await Assert.ThrowsAsync<RuleException>(() => SaveAsync(null, form.Input, ""))).Key);
    }

    [DbFact]
    public async Task What_cannot_be_written_cannot_be_saved()
    {
        var form = (await GetAsync(null)).Input with { Name = "Geht nicht", Format = OutputKind.Json, Json = new JsonInput { Within = true, Template = """{"a":1}""" } };
        Assert.Equal("OutputProblem.NoPlaceForRows", (await Assert.ThrowsAsync<RuleException>(() => SaveAsync(null, form, ""))).Key);
        Assert.Equal("OutputProblem.NoPlaceForRows", (await Assert.ThrowsAsync<RuleException>(() => PreviewAsync(form))).Key);
        Assert.Contains("\"sku\": \"F-4410\"", (await PreviewAsync(form with { Json = new JsonInput() })).Text, StringComparison.Ordinal);
    }

    /// <summary>"brand" and "brand+" are two names, and in XML one. The files of the night once simply stopped.</summary>
    [DbFact]
    public async Task A_field_cannot_take_a_name_that_stops_a_file()
    {
        Assert.Equal("Archiv", Assert.Single((await RenameAsync("brand+")).Values));
        Assert.Contains("<brand>", (await PreviewAsync((await GetAsync((await ViewAsync()).Outputs.Single(output => output.Key == "archive1").Id)).Input)).Text, StringComparison.Ordinal);

        Task<RuleException> RenameAsync(string technical) => Assert.ThrowsAsync<RuleException>(async () =>
        {
            var parts = (await ViewAsync()).Parts;
            var form = FieldInput.Of(parts.Fields.Find("mpn")!, parts.Words.Of("mpn"), "de") with { TechnicalName = technical };
            await app.WithAsync(sp => sp.GetRequiredService<TargetService>().SaveFieldAsync(app.Editor, app.Target, "mpn", form, parts.SeenField("mpn")));
        });
    }

    [DbFact]
    public async Task Of_two_people_with_the_same_form_the_second_one_is_told()
    {
        var id = (await ViewAsync()).Outputs.Single(output => output.Key == "cashdesk").Id;
        var form = await GetAsync(id);
        await SaveAsync(id, form.Input with { Description = "Für die Kasse" }, form.Seen);
        await Assert.ThrowsAsync<ConflictException>(() => SaveAsync(id, form.Input with { Description = "Anders" }, form.Seen));
        await Assert.ThrowsAsync<ConflictException>(() => OutputsAsync(outputs => outputs.DeleteAsync(app.Editor, app.Target, id, form.Seen)));
    }

    [DbFact]
    public async Task Moving_an_output_does_not_disturb_whoever_edits_it()
    {
        var before = (await ViewAsync()).Outputs;
        var form = await GetAsync(before[0].Id);
        var turned = before.Select(output => output.Key).Reverse().ToList();
        await OutputsAsync(outputs => outputs.OrderAsync(app.Editor, app.Target, turned, OutputService.SeenOrder(before.Select(output => output.Key))));
        Assert.Equal(turned, (await ViewAsync()).Outputs.Select(output => output.Key));
        await SaveAsync(before[0].Id, form.Input, form.Seen);
        await Assert.ThrowsAsync<ConflictException>(() => OutputsAsync(outputs => outputs.OrderAsync(app.Editor, app.Target, turned, OutputService.SeenOrder(before.Select(output => output.Key)))));
    }

    [DbFact]
    public async Task An_output_is_only_found_under_its_own_target()
    {
        var other = await app.WithAsync(sp => sp.GetRequiredService<TargetService>().SaveAsync(app.Editor, null, new TargetInput("Fremdes Ziel", null, null), ""));
        var id = (await ViewAsync()).Outputs[0].Id;
        await Assert.ThrowsAsync<NotFoundException>(() => app.WithAsync(sp => sp.GetRequiredService<OutputService>().GetAsync(app.Editor, other, id)));
        await Assert.ThrowsAsync<NotFoundException>(() => OutputsAsync(outputs => outputs.DeleteAsync(app.Editor, other, id, "")));
        await Assert.ThrowsAsync<NotFoundException>(() => OutputsAsync(outputs => outputs.PreviewAsync(app.Editor, 4711, new OutputInput())));
    }

    [DbFact]
    public async Task The_sample_is_made_once_and_does_not_come_back()
    {
        await app.WithAsync(sp => sp.GetRequiredService<SampleMaker>().MakeMissingAsync());
        Assert.Equal(1, await app.WithDbAsync(db => db.Targets.CountAsync(x => x.Key == "articles")));
        var view = await ViewAsync();
        Assert.Equal((27, SampleTarget.Target("de").Name), (view.Parts.Fields.Rows.Count, view.Name));
        Assert.Empty(new[] { "webshop1", "cashdesk", "archive1" }.Except(view.Outputs.Select(output => output.Key)));
        var rules = await app.WithDbAsync(db => db.Rules.OrderBy(x => x.Key).ToListAsync());
        Assert.Equal(["repeated", "tidytext"], rules.Select(rule => rule.Key));
        Assert.Equal((RuleStage.Result, (long?)app.Target, new DropRepeated("sku", Occurrence.Last)), (rules[0].Stage, rules[0].TargetId, rules[0].Content.Row));
    }

    private Task<TargetView> ViewAsync() => app.WithAsync(sp => sp.GetRequiredService<TargetService>().GetAsync(app.Editor, app.Target));

    private Task<OutputView> GetAsync(long? id) => app.WithAsync(sp => sp.GetRequiredService<OutputService>().GetAsync(app.Editor, app.Target, id));

    private Task SaveAsync(long? id, OutputInput input, string seen) => OutputsAsync(outputs => outputs.SaveAsync(app.Editor, app.Target, id, input, seen));

    private Task<OutputPreview> PreviewAsync(OutputInput input) => app.WithAsync(sp => sp.GetRequiredService<OutputService>().PreviewAsync(app.Editor, app.Target, input));

    private Task OutputsAsync(Func<OutputService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<OutputService>()));
}
