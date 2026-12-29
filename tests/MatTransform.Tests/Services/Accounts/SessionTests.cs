using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Accounts;

[Collection(DatabaseCollection.Name)]
public sealed class SessionTests(TestApp app) : IClassFixture<TestApp>
{
    [DbTheory]
    [InlineData(false, 12)]
    [InlineData(true, 30 * 24)]
    public async Task It_ends_when_nobody_uses_it_and_each_use_begins_the_time_anew(bool persistent, int hours)
    {
        var person = await app.AddPersonAsync("Time" + hours);
        var token = await StartAsync(person, persistent);
        app.Clock.Move(TimeSpan.FromHours(hours - 1));
        Assert.NotNull(await FindAsync(token));
        app.Clock.Move(TimeSpan.FromHours(hours - 1));
        Assert.NotNull(await FindAsync(token));
        app.Clock.Move(TimeSpan.FromHours(hours + 1));
        Assert.Null(await FindAsync(token));
    }

    [DbFact]
    public async Task Another_role_and_a_closed_account_count_at_the_next_request()
    {
        var person = await app.AddPersonAsync("Lowered", AppRole.Administrator);
        var token = await StartAsync(person);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Viewer)));
        Assert.Equal(AppRole.Viewer, (await FindAsync(token))!.Person.Role);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Disabled, true)));
        Assert.Null(await FindAsync(token));
    }

    [DbFact]
    public async Task Somebody_ends_only_the_own_ones()
    {
        var (mine, other) = (await app.AddPersonAsync("Mine"), await app.AddPersonAsync("Other"));
        var (here, there, foreign) = (await StartAsync(mine), await StartAsync(mine), await StartAsync(other));
        var session = (await FindAsync(here))!;
        var lines = await app.WithAsync(sp => sp.GetRequiredService<SessionService>().ListAsync(session));
        Assert.Equal([true, false], lines.Select(line => line.Current));

        await app.WithAsync(async sp => await sp.GetRequiredService<SessionService>().EndAsync(mine, (await sp.GetRequiredService<SessionService>().FindAsync(foreign))!.Id));
        Assert.NotNull(await FindAsync(foreign));
        await app.WithAsync(sp => sp.GetRequiredService<SessionService>().EndOthersAsync(session));
        Assert.NotNull(await FindAsync(here));
        Assert.Null(await FindAsync(there));
        Assert.NotNull(await FindAsync(foreign));
    }

    [DbFact]
    public async Task The_table_does_not_hold_what_the_cookie_holds()
    {
        var token = await StartAsync(await app.AddPersonAsync("Hash"));
        var hashes = await app.WithDbAsync(db => db.Sessions.Select(x => x.TokenHash).ToListAsync());
        Assert.All(hashes, hash => Assert.Equal(32, hash.Length));
        Assert.Null(await FindAsync(Convert.ToBase64String(hashes[0])));
        Assert.Null(await FindAsync(token + "x"));
        Assert.Null(await FindAsync(new string('x', 5000)));
    }

    private Task<Session?> FindAsync(string token) => app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token));

    private async Task<string> StartAsync(Person person, bool persistent = false) =>
        (await app.WithAsync(sp => sp.GetRequiredService<SignInService>().SignInAsync(person.Email, TestApp.Password, persistent, new ClientInfo("192.0.2.1", new string('a', 1000)))))!;
}
