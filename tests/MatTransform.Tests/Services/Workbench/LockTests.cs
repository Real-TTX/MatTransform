using MatTransform.Core;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.People;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Workbench;

/// <summary>Two people hold things in the same order, so neither waits for the other for ever: the database would end one of them with an error that nobody understands.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class LockTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly DropRepeated Twice = new("sku", Occurrence.Last);

    /// <summary>Saving waits for the target first. A rule that is kept must not hold the draft by then.</summary>
    [DbFact]
    public async Task A_rule_is_kept_while_the_profile_is_saved()
    {
        var (person, draft) = await app.BeginEveryAsync("1;A;;1,00;;;;\n1;B;;2,00;;;;\n");
        await app.ChangeAsync(person, draft, content => RuleEdit.Add(content, RuleStage.Result, Twice, out _));
        var view = await app.OutputAsync(person, draft);
        Task? save = null, keep = null;
        await WhileAsync($"""select 1 from "Target" where "Id" = {view.Draft.TargetId} for update""", async waiting =>
        {
            save = app.SaveAsync(person, draft, new SaveOrder(view.Draft.Revision, PutOut: true, view.Output!.Seen));
            await waiting(1);
            keep = app.BenchAsync(service => service.KeepRuleAsync(person, draft, view.Draft.Revision, RuleStage.Result, StepKeys.Of([Twice])[0], "Doppelte " + person.Id));
            await waiting(2);
        });
        await save!;
        await Assert.ThrowsAsync<NotFoundException>(() => keep!); // the draft has become a profile
        Assert.False(await app.WithDbAsync(db => db.Rules.AnyAsync(x => x.Name == "Doppelte " + person.Id)));
    }

    /// <summary>Whoever saves needs the own account at the end, for the version and the log. An administrator who deletes it must not hold it and wait for the draft.</summary>
    [DbFact]
    public async Task A_person_is_deleted_while_saving()
    {
        var admin = await app.AddPersonAsync("Chef" + Guid.NewGuid().ToString("N")[..8], AppRole.Administrator);
        var (person, draft) = await app.BeginEveryAsync("1;A;;1,00;;;;\n");
        var saved = await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        draft = await app.ReopenAsync(person, saved.Delivery!.Value);
        var view = await app.OutputAsync(person, draft);
        Task? save = null, delete = null;
        await WhileAsync($"""select 1 from "Target" where "Id" = {view.Draft.TargetId} for update""", async waiting =>
        {
            save = app.SaveAsync(person, draft, new SaveOrder(view.Draft.Revision, PutOut: true, view.Output!.Seen));
            await waiting(1);
            delete = app.WithAsync(sp => sp.GetRequiredService<PeopleService>().DeleteAsync(admin, person.Id));
            await waiting(2);
        });
        await save!;
        await delete!;
        Assert.False(await app.WithDbAsync(db => db.Accounts.AnyAsync(x => x.Id == person.Id)));
        Assert.Equal(2, await app.WithDbAsync(db => db.Versions.CountAsync(x => x.ProfileId == saved.Profile)));
    }

    /// <summary>Holds something while the others line up behind it, and lets go then.</summary>
    /// <param name="line">Gets what waits until so many of them stand still.</param>
    private Task WhileAsync(FormattableString hold, Func<Func<int, Task>, Task> line) => app.WithDbAsync(async db =>
    {
        await using var work = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync(hold);
        await line(count => WaitingAsync(db, count));
        await work.RollbackAsync();
        return true;
    });

    private static async Task WaitingAsync(AppDbContext db, int count)
    {
        for (var i = 0; await db.Database.SqlQuery<int>($"""select count(*)::int as "Value" from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'""").SingleAsync() < count; i++)
        {
            Assert.True(i < 200, "Nobody waits.");
            await Task.Delay(25);
            await db.Database.ExecuteSqlAsync($"select pg_stat_clear_snapshot()"); // a transaction sees the same picture for ever
        }
    }
}
