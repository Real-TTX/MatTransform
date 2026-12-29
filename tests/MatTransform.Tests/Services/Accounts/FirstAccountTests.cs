using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Accounts;

[Collection(DatabaseCollection.Name)]
public sealed class FirstAccountTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Of_several_who_register_at_the_same_moment_only_one_gets_in_and_is_the_administrator()
    {
        // the password of the settings has to be a good one, too: nobody is made with a weak one
        await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(sp => sp.GetRequiredService<AccountService>().SeedAsync(null, "short")));

        var tries = await Task.WhenAll(Enumerable.Range(0, 5).Select(async i =>
        {
            try
            {
                return await app.WithAsync(sp => sp.GetRequiredService<AccountService>().RegisterFirstAsync("Person " + i, $"person{i}@example.com", TestApp.Password, "de", new ClientInfo(null, null)));
            }
            catch (ForbiddenException)
            {
                return null;
            }
        }));
        var token = Assert.Single(tries, token => token is not null);
        var account = await app.WithDbAsync(db => db.Accounts.SingleAsync());
        Assert.Equal(AppRole.Administrator, account.Role);
        Assert.Equal(account.Id, (await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token)))!.Person.Id);
        Assert.False(await app.WithAsync(sp => sp.GetRequiredService<AccountService>().SeedAsync("late@example.com", TestApp.Password)));
    }
}

/// <summary>An installation that gets its administrator from the settings.</summary>
public sealed class SeededApp(TestDatabases databases) : TestApp(databases)
{
    public const string Address = "Boss@Example.com";
    public const string Generated = "k3Jv9-Qm2xT7wZp4";

    protected override void Extend(IWebHostBuilder host) => host.UseSetting("MATTRANSFORM_ADMIN_EMAIL", Address).UseSetting("MATTRANSFORM_ADMIN_PASSWORD", Generated);
}

[Collection(DatabaseCollection.Name)]
public sealed class SeededAccountTests(SeededApp app) : IClassFixture<SeededApp>
{
    [DbFact]
    public async Task The_settings_make_the_administrator_and_nobody_can_register()
    {
        using var browser = app.Browser();
        Assert.Equal("/login", (await browser.GetAsync("/register")).Location);
        Assert.Equal("/", (await browser.FillAsync("/login", ("Email", "boss@example.com"), ("Password", SeededApp.Generated))).Location);

        // a second start changes nothing, not even with another password
        Assert.False(await app.WithAsync(sp => sp.GetRequiredService<AccountService>().SeedAsync(null, "another-Password-1")));
        Assert.Equal(1, await app.WithDbAsync(db => db.Accounts.CountAsync(x => x.Role == AppRole.Administrator)));
    }
}
