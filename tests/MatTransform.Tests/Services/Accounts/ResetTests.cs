using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.People;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Accounts;

/// <summary>An app that can send mails.</summary>
public sealed class MailApp(TestDatabases databases) : TestApp(databases)
{
    protected override Task PrepareAsync() => ConnectMailAsync();
}

[Collection(DatabaseCollection.Name)]
public sealed class ResetTests(MailApp app) : IClassFixture<MailApp>
{
    private const string New = "quite another one 7";
    private static readonly ClientInfo Client = new(null, "test");

    [DbFact]
    public async Task A_forgotten_password_is_set_anew_with_the_link_from_the_mail()
    {
        var person = await app.AddPersonAsync("Forgot");
        using var before = await app.BrowserAsync(person);
        var token = await AskAsync(" FORGOT@example.com ");
        Assert.True(await WorksAsync(token));
        Assert.True(await WorksAsync(token)); // looking does not use it up

        var opened = await ResetAsync(token);
        Assert.Equal(person.Id, (await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(opened)))!.Person.Id);
        Assert.StartsWith("/login", (await before.GetAsync("/about")).Location, StringComparison.Ordinal);
        Assert.Null(await SignInAsync(person, TestApp.Password));
        Assert.NotNull(await SignInAsync(person, New));
        await Assert.ThrowsAsync<NotFoundException>(() => ResetAsync(token));

        await app.WorkAsync();
        Assert.Equal(["Neues Passwort setzen", "Dein Passwort wurde geändert"], app.Mail.To(person.Email).Select(letter => letter.Subject));
        Assert.Contains(await app.LogAsync(), line => line.Action == LogAction.PasswordReset && line.AccountId == person.Id);
    }

    /// <summary>No administrator can sign in any more, and somebody sits at the server.</summary>
    [DbFact]
    public async Task The_command_in_the_shell_writes_a_link_and_the_log_says_so()
    {
        var person = await app.AddPersonAsync("Ashore", AppRole.Administrator);
        var (code, text) = await ShellAsync(" ASHORE@example.com ");
        var link = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[^1];
        Assert.Equal(0, code);
        Assert.StartsWith(TestApp.PublicUrl + "/reset?token=", link, StringComparison.Ordinal);
        await ResetAsync(link.Split('=')[1]);
        Assert.NotNull(await SignInAsync(person, New));
        var line = Assert.Single(await app.LogAsync(), line => line.Action == LogAction.PasswordLinkInShell);
        Assert.Equal((null, "Ashore"), (line.AccountId, Assert.Single(line.Values)));

        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Disabled, true)));
        foreach (var address in new[] { "nobody@example.com", person.Email, "no address" })
        {
            (code, text) = await ShellAsync(address);
            Assert.Equal((1, false), (code, text.Contains("token", StringComparison.Ordinal)));
        }

        async Task<(int, string)> ShellAsync(string email)
        {
            var output = new StringWriter();
            return (await PasswordLink.WriteAsync(app.Scopes, email, output), output.ToString());
        }
    }

    [DbFact]
    public async Task Of_two_clicks_at_the_same_moment_one_counts()
    {
        await app.AddPersonAsync("Clicks");
        var token = await AskAsync("clicks@example.com");
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Record.ExceptionAsync(() => ResetAsync(token))));
        Assert.Single(results, result => result is null);
        Assert.All(results.OfType<Exception>(), result => Assert.IsType<NotFoundException>(result));
    }

    [DbFact]
    public async Task Nobody_gets_more_than_three_links_an_hour_not_even_when_asked_for_at_the_same_moment()
    {
        var person = await app.AddPersonAsync("Often");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => app.WithAsync(sp => sp.GetRequiredService<ResetService>().AskAsync(person.Email))));
        await app.WorkAsync();
        Assert.Equal(3, app.Mail.To(person.Email).Count);
        app.Clock.Move(TimeSpan.FromMinutes(61));
        await AskAsync(person.Email);
        Assert.Equal(4, app.Mail.To(person.Email).Count);
    }

    [DbFact]
    public async Task An_address_without_an_open_account_gets_nothing()
    {
        var closed = await app.AddPersonAsync("Closed");
        var token = await AskAsync(closed.Email);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == closed.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Disabled, true)));
        Assert.False(await WorksAsync(token));
        await Assert.ThrowsAsync<NotFoundException>(() => ResetAsync(token));

        foreach (var address in new[] { closed.Email, "nobody@example.com", "no address", "", null })
        {
            await app.WithAsync(sp => sp.GetRequiredService<ResetService>().AskAsync(address));
        }

        await app.WorkAsync();
        Assert.Single(app.Mail.To(closed.Email));
        Assert.Empty(app.Mail.To("nobody@example.com"));
    }

    [DbFact]
    public async Task After_an_hour_the_link_is_old_and_a_mail_that_still_waits_is_given_up()
    {
        var person = await app.AddPersonAsync("Late");
        var token = await AskAsync(person.Email);
        await app.WithAsync(sp => sp.GetRequiredService<ResetService>().AskAsync(person.Email));
        app.Clock.Move(TimeSpan.FromMinutes(61));
        Assert.False(await WorksAsync(token));
        await app.WorkAsync();
        Assert.Single(app.Mail.To(person.Email));
        Assert.Equal((JobState.Failed, "Late"), await app.WithDbAsync(db => db.Jobs.SingleAsync()) is var job ? (job.State, job.Error) : default);
    }

    [DbFact]
    public async Task It_opens_a_locked_password_and_leaves_the_count_of_the_codes_alone()
    {
        var person = await app.AddPersonAsync("Locked");
        for (var i = 0; i < 5; i++)
        {
            await SignInAsync(person, "wrong");
        }

        await app.WithDbAsync(db => db.Tries.Where(x => x.AccountId == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedCodes, 4)));
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.TwoFactorAt, DateTime.UtcNow)));
        var opened = await ResetAsync(await AskAsync(person.Email));
        Assert.NotNull(await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindHalfAsync(opened))); // the link does not replace the code
        Assert.Null(await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(opened)));
        var tries = await app.WithDbAsync(db => db.Tries.SingleAsync(x => x.AccountId == person.Id));
        Assert.Equal((0, null, 4), (tries.FailedSignIns, tries.LockedUntil, tries.FailedCodes));
    }

    [DbFact]
    public async Task A_weak_password_does_not_use_the_link_up()
    {
        var person = await app.AddPersonAsync("Weak");
        var token = await AskAsync(person.Email);
        Assert.Equal("Password", (await Assert.ThrowsAsync<RuleException>(() => ResetAsync(token, "12345678"))).Field);
        Assert.True(await WorksAsync(token));
    }

    [DbFact]
    public async Task An_administrator_makes_a_link_and_an_earlier_one_ends()
    {
        var (admin, person) = (await app.AddPersonAsync("Desk", AppRole.Administrator), await app.AddPersonAsync("Call"));
        var (first, second) = (await MakeAsync(), await MakeAsync());
        Assert.False(await WorksAsync(first));
        var asked = await AskAsync(person.Email);
        await ResetAsync(second);
        Assert.False(await WorksAsync(asked)); // with a new password all links end
        Assert.NotNull(await SignInAsync(person, New));

        async Task<string> MakeAsync() => (await app.WithAsync(sp => sp.GetRequiredService<PeopleService>().NewPasswordAsync(admin, person.Id))).Split('=')[1];
    }

    [DbTheory]
    [InlineData("the person changes the password")]
    [InlineData("the person changes the address")]
    [InlineData("an administrator changes the address")]
    [InlineData("an administrator blocks the person")]
    public async Task An_open_link_is_worth_nothing_any_more_when(string something)
    {
        var name = "Open" + Guid.NewGuid().ToString("N")[..6];
        var (admin, person) = (await app.AddPersonAsync("Admin" + name, AppRole.Administrator), await app.AddPersonAsync(name));
        var asked = await AskAsync(person.Email);
        var made = (await app.WithAsync(sp => sp.GetRequiredService<PeopleService>().NewPasswordAsync(admin, person.Id))).Split('=')[1];
        switch (something)
        {
            case "the person changes the password":
                var session = await app.WithAsync(async sp => await sp.GetRequiredService<SessionService>().FindAsync(await SignInAsync(person, TestApp.Password)));
                await app.WithAsync(sp => sp.GetRequiredService<AccountService>().ChangePasswordAsync(session!, TestApp.Password, New));
                break;
            case "the person changes the address":
                await app.WithAsync(sp => sp.GetRequiredService<AccountService>().ChangeEmailAsync(person, "new" + person.Email, TestApp.Password));
                break;
            case "an administrator changes the address":
                await SaveAsync(input => input with { Email = "new" + person.Email });
                break;
            default:
                await SaveAsync(input => input with { Disabled = true });
                await SaveAsync(input => input with { Disabled = false }); // a link from before does not come back to life
                break;
        }

        Assert.False(await WorksAsync(asked));
        Assert.False(await WorksAsync(made));

        Task SaveAsync(Func<PersonInput, PersonInput> change) => app.WithAsync(async sp =>
        {
            var people = sp.GetRequiredService<PeopleService>();
            var now = await people.GetAsync(admin, person.Id);
            await people.SaveAsync(admin, person.Id, change(new PersonInput(now.Name, now.Email, now.Role, now.Disabled, now.Version)));
        });
    }

    /// <summary>Asks for a link and takes it out of the mail.</summary>
    private async Task<string> AskAsync(string email)
    {
        await app.WithAsync(sp => sp.GetRequiredService<ResetService>().AskAsync(email));
        await app.WorkAsync();
        var path = FakeMail.PathIn(app.Mail.All.Last(letter => string.Equals(letter.To, email.Trim(), StringComparison.OrdinalIgnoreCase)), TestApp.PublicUrl);
        Assert.StartsWith("/reset?token=", path, StringComparison.Ordinal);
        return path.Split('=')[1];
    }

    private Task<bool> WorksAsync(string token) => app.WithAsync(sp => sp.GetRequiredService<ResetService>().WorksAsync(token));

    private Task<string> ResetAsync(string token, string password = New) => app.WithAsync(sp => sp.GetRequiredService<ResetService>().ResetAsync(token, password, Client));

    private Task<string?> SignInAsync(Person person, string password) => app.WithAsync(sp => sp.GetRequiredService<SignInService>().SignInAsync(person.Email, password, false, Client));
}
