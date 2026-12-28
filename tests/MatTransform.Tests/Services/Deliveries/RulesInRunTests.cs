using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Log;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>Rules for whole rows on the way of a list to its files.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RulesInRunTests(SampleApp app) : IClassFixture<SampleApp>
{
    private const string List = "sku;name;gtin;price;weight;pack;since;active\n1;Hammer;;1,00;;;;ja\n2;Zange;;;;;;nein\n1;Hammer neu;;3,00;;;;ja\n4;Feile;;auf Anfrage;;;;\n5;Säge;;9,00;;;;ja\n";
    private static readonly RowRule NoPrice = new DropWhen(new Condition("price", Comparison.IsEmpty)), Fill = new FillFromAbove("active"), Twice = new DropRepeated("sku", Occurrence.Last);

    [DbFact]
    public async Task What_a_rule_leaves_out_is_counted_apart_from_what_is_wrong()
    {
        var (person, delivery) = await PutOutAsync();
        var result = await app.ResultAsync(person, delivery);
        var run = result.Written!;
        Assert.Equal((5, 2, 1, 2), (run.Read, run.Good, run.HeldBack, run.Dropped));
        Assert.Equal([(Stage.Rows, 0, 1), (Stage.Rows, 1, 1), (Stage.Result, 0, 1)], run.Rules.Select(rule => (rule.Stage, rule.Rule, rule.Rows)));
        var text = Encoding.UTF8.GetString(await app.DownloadAsync(person, delivery, result.Files[0]));
        Assert.Equal(["Hammer neu", "Säge"], text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(line => line.Split(';')[1]));

        // what stays out because of an error is shown as the file has it, not as a rule has filled it
        var held = Assert.Single(run.Held.Rows);
        Assert.Equal((5, null), (held.Number, held.Cells[7]));
        var rest = Encoding.UTF8.GetString(await app.DownloadAsync(person, delivery, result.Rest!));
        Assert.EndsWith("4;Feile;;auf Anfrage;;;;", rest.TrimEnd(), StringComparison.Ordinal);
        Assert.DoesNotContain("Zange", rest, StringComparison.Ordinal);

        var lines = (await app.LogAsync()).Where(line => line.DeliveryId == delivery && line.Action == LogAction.FilesWritten).ToList();
        Assert.EndsWith(", 2 weggelassen", LogSentence.InHistory(LogAction.FilesWritten, Assert.Single(lines).Values, "de"), StringComparison.Ordinal);
        Assert.EndsWith(", left out: 2", LogSentence.Of(LogAction.FilesWritten, lines[0].Values, "en"), StringComparison.Ordinal);
        Assert.DoesNotContain("weggelassen", LogSentence.Of(LogAction.FilesWritten, [.. lines[0].Values.Take(4)], "de"), StringComparison.Ordinal); // a line from before there were rules
    }

    [DbFact]
    public async Task Lists_that_wait_follow_the_new_rules()
    {
        var (person, delivery) = await PutOutAsync();
        var profile = (await app.DeliveryAsync(delivery)).ProfileId!.Value;
        var waits = await app.CalculateAsync(person, profile, "wartet.csv", List);
        Assert.Equal((2, 2), await CountsAsync());
        var draft = (await app.OpenAsync(person, delivery)).Id;
        await app.ChangeAsync(person, draft, content => RuleEdit.Switch(content, RuleStage.Result, StepKeys.Of([Twice])[0]));
        await app.SaveAsync(person, draft, putOut: false);
        await app.WorkAsync("files");
        Assert.Equal((3, 1), await CountsAsync());
        var title = await app.WithDbAsync(db => db.Versions.Where(x => x.ProfileId == profile).OrderByDescending(x => x.Number).Select(x => x.Title).FirstAsync());
        Assert.Contains("Regeln für das Ergebnis geändert", title!.Text("de"), StringComparison.Ordinal);

        async Task<(int, int)> CountsAsync() => (await app.ResultAsync(person, waits)).Run is { } run ? (run.Good, run.Dropped) : default;
    }

    [DbFact]
    public async Task A_rule_without_its_column_stops_the_list_and_names_it()
    {
        var (person, delivery) = await PutOutAsync();
        var profile = (await app.DeliveryAsync(delivery)).ProfileId!.Value;
        var other = await app.CalculateAsync(person, profile, "ohne.csv", List.Replace(";active", ";aktiv", StringComparison.Ordinal));
        var run = (await app.ResultAsync(person, other)).Run!;
        Assert.True(run.IsBlocked);
        Assert.Contains("active", Assert.Single(run.Reasons, reason => reason.Code == CheckCode.ColumnsMissing).Text("de"), StringComparison.Ordinal);
    }

    /// <summary>Whoever deletes it is refused. If it is gone all the same, no price list goes out without it.</summary>
    [DbFact]
    public async Task A_saved_rule_or_a_field_that_is_gone_stops_the_list_and_is_named()
    {
        var name = "Verschwunden " + Guid.NewGuid().ToString("N")[..6];
        var rule = await app.WithDbAsync(async db =>
        {
            var added = db.Rules.Add(new SavedRule { Name = name, NameKey = name, Stage = RuleStage.Rows, Content = new RuleContent(null, NoPrice) }).Entity;
            await db.SaveChangesAsync();
            return added;
        });
        var (person, delivery) = await PutOutAsync(new SavedRowRule(rule.Key));
        var profile = (await app.DeliveryAsync(delivery)).ProfileId!.Value;
        await app.WithDbAsync(db => db.Rules.Where(x => x.Id == rule.Id).ExecuteDeleteAsync());
        var run = (await app.ResultAsync(person, await app.CalculateAsync(person, profile, "neu.csv", List))).Run!;
        Assert.Equal((true, CheckCode.RulesMissing), (run.IsBlocked, run.Reasons.First(reason => reason.Blocks).Code));

        (person, delivery) = await PutOutAsync(NoPrice);
        profile = (await app.DeliveryAsync(delivery)).ProfileId!.Value;
        await app.WithDbAsync(async db =>
        {
            var target = await db.Targets.SingleAsync(x => db.Profiles.Any(one => one.Id == profile && one.TargetId == x.Id));
            target.Fields = target.Fields with { Rows = [.. target.Fields.Rows.Where(row => row.Field.Id != "sku")] };
            return await db.SaveChangesAsync();
        });
        run = (await app.ResultAsync(person, await app.CalculateAsync(person, profile, "neuer.csv", List))).Run!;
        Assert.True(run.IsBlocked);
        Assert.Contains(run.Reasons, reason => reason.Code == CheckCode.RuleFieldsGone);
    }

    /// <summary>A profile, a draft and a result from before there were rules know nothing of them.</summary>
    [DbFact]
    public async Task What_was_stored_without_rules_can_still_be_opened_and_put_out()
    {
        var person = await app.AddPersonAsync("Older" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var saved = await app.PutOutAsync(person, await app.TargetAsync(new CsvFormat()), "Pellin " + person.Id, List);
        var delivery = saved.Delivery!.Value;
        var waits = await app.CalculateAsync(person, saved.Profile, "wartet.csv", List);
        var draft = await app.ReopenAsync(person, delivery);
        foreach (var (table, column, own) in new[] { ("ProfileDraft", "Content", $"\"Id\" = {draft}"), ("ProfileVersion", "Content", $"\"ProfileId\" = {saved.Profile}"), ("DeliveryRun", "Input", $"\"DeliveryId\" in ({delivery}, {waits})") })
        {
            var forget = """update "TABLE" set "COLUMN" = replace(replace(replace("COLUMN"::text, ',"rowRules":[]', ''), ',"resultRules":[]', ''), ',"goneRuleFields":{}', '')::json""".Replace("TABLE", table, StringComparison.Ordinal).Replace("COLUMN", column, StringComparison.Ordinal).Replace("{}", "{{}}", StringComparison.Ordinal);
            var known = """select count(*)::int as "Value" from "TABLE" where "COLUMN"::text ~ 'owRules|esultRules|goneRule' and OWN""".Replace("TABLE", table, StringComparison.Ordinal).Replace("COLUMN", column, StringComparison.Ordinal).Replace("OWN", own, StringComparison.Ordinal);
            await app.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(forget));
            Assert.Equal(0, await app.WithDbAsync(db => db.Database.SqlQueryRaw<int>(known).SingleAsync()));
        }

        var run = (await app.ResultAsync(person, waits)).Run!;
        Assert.Equal((3, 2, 0, 0), (run.Good, run.HeldBack, run.Dropped, run.Rules.Count));
        await app.OrdersAsync(orders => orders.PutOutAsync(person, waits, run.Id, [.. run.Input.Outputs.Select(output => output.Key)]));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(waits)).State);
        await app.ChangeAsync(person, draft, content => RuleEdit.Add(content, RuleStage.Result, Twice, out _));
        Assert.Equal(1, (await app.OutputAsync(person, draft)).Count.Tally!.Dropped);
    }

    private async Task<(Person Person, long Delivery)> PutOutAsync(RowRule? first = null)
    {
        var person = await app.AddPersonAsync("Runs" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var draft = await app.BeginAsync(person, await app.TargetAsync(new CsvFormat()), "Lindvogel " + person.Id, List);
        await app.ChangeAsync(person, draft, content => content with { Profile = content.Profile with { RowRules = [first ?? NoPrice, Fill], ResultRules = [Twice] } });
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        return (person, saved.Delivery!.Value);
    }
}
