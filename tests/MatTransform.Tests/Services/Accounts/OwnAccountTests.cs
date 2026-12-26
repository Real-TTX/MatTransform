using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Accounts;

[Collection(DatabaseCollection.Name)]
public sealed class OwnAccountTests(TestApp app) : IClassFixture<TestApp>
{
    private const string NewPassword = "Another-1-Password";

    [DbFact]
    public async Task A_new_address_needs_the_password_and_belongs_to_nobody_else()
    {
        var person = await app.AddPersonAsync("Move");
        await app.AddPersonAsync("Taken");
        await RefusedAsync("Rule.PasswordWrong", "Password", accounts => accounts.ChangeEmailAsync(person, "moved@example.com", "wrong"));
        await RefusedAsync("Rule.EmailTaken", "Email", accounts => accounts.ChangeEmailAsync(person, "TAKEN@example.com", TestApp.Password));
        await RefusedAsync("Rule.Email", "Email", accounts => accounts.ChangeEmailAsync(person, "moved", TestApp.Password));

        await RunAsync(accounts => accounts.ChangeEmailAsync(person, " Moved@Example.com ", TestApp.Password));
        Assert.Null(await SignInAsync(person.Email));
        Assert.NotNull(await SignInAsync("moved@example.com"));
        Assert.Equal("Moved@Example.com", await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).Select(x => x.Email).SingleAsync()));

        // only another way to write it
        await RunAsync(accounts => accounts.ChangeEmailAsync(person, "moved@example.com", TestApp.Password));
    }

    [DbFact]
    public async Task A_new_password_signs_out_everywhere_else()
    {
        var person = await app.AddPersonAsync("Change");
        var (here, there) = (await SignInAsync(person.Email), await SignInAsync(person.Email));
        var session = (await FindAsync(here))!;
        await RefusedAsync("Rule.PasswordWrong", "Old", accounts => accounts.ChangePasswordAsync(session, "wrong", NewPassword));
        await RefusedAsync("Rule.PasswordShort", "Password", accounts => accounts.ChangePasswordAsync(session, TestApp.Password, "short"));
        await RefusedAsync("Rule.PasswordSame", "Password", accounts => accounts.ChangePasswordAsync(session, TestApp.Password, TestApp.Password));
        await RunAsync(accounts => accounts.ChangePasswordAsync(session, TestApp.Password, NewPassword));
        Assert.NotNull(await FindAsync(here));
        Assert.Null(await FindAsync(there));
        Assert.Null(await SignInAsync(person.Email));
        Assert.NotNull(await SignInAsync(person.Email, NewPassword));
    }

    [DbFact]
    public async Task Whoever_found_an_open_browser_cannot_try_out_the_password_there()
    {
        var person = await app.AddPersonAsync("Open");
        for (var i = 0; i < 5; i++)
        {
            await RefusedAsync("Rule.PasswordWrong", "Password", accounts => accounts.ChangeEmailAsync(person, "thief@example.com", "guess " + i));
        }

        await RefusedAsync("Rule.Wait", "Password", accounts => accounts.ChangeEmailAsync(person, "thief@example.com", TestApp.Password));
    }

    [DbFact]
    public async Task Name_language_and_look_are_kept()
    {
        var person = await app.AddPersonAsync("Profile");
        await RunAsync(accounts => accounts.SaveProfileAsync(person, " Berta Beispiel ", "en"));
        await RunAsync(accounts => accounts.SaveThemeAsync(person, Themes.Dark));
        var account = await app.WithDbAsync(db => db.Accounts.SingleAsync(x => x.Id == person.Id));
        Assert.Equal(("Berta Beispiel", "en", "dark"), (account.Name, account.Language, account.Theme));

        await RunAsync(accounts => accounts.SaveThemeAsync(person, "system"));
        await RunAsync(accounts => accounts.SaveLanguageAsync(person, "xx"));
        account = await app.WithDbAsync(db => db.Accounts.SingleAsync(x => x.Id == person.Id));
        Assert.Equal(("de", null), (account.Language, account.Theme));

        await RefusedAsync("Rule.Name", "Name", accounts => accounts.SaveProfileAsync(person, "  ", "de"));
        await RefusedAsync("Rule.Name", "Name", accounts => accounts.SaveProfileAsync(person, "a\0b", "de"));
        await RefusedAsync("Rule.TooLong", "Name", accounts => accounts.SaveProfileAsync(person, new string('a', Limits.PersonName + 1), "de"));
    }

    [DbFact]
    public async Task Quick_clicks_do_not_stand_in_each_others_way()
    {
        var person = await app.AddPersonAsync("Quick");
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => RunAsync(accounts => accounts.SaveThemeAsync(person, i % 2 == 0 ? Themes.Dark : Themes.Light))));
        Assert.NotNull(await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).Select(x => x.Theme).SingleAsync()));
    }

    private Task RunAsync(Func<AccountService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<AccountService>()));

    private async Task RefusedAsync(string key, string field, Func<AccountService, Task> work)
    {
        var refused = await Assert.ThrowsAsync<RuleException>(() => RunAsync(work));
        Assert.Equal((key, field), (refused.Key, refused.Field));
    }

    private Task<Session?> FindAsync(string? token) => app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token));

    private Task<string?> SignInAsync(string email, string password = TestApp.Password) =>
        app.WithAsync(sp => sp.GetRequiredService<SignInService>().SignInAsync(email, password, false, new ClientInfo(null, null)));
}
