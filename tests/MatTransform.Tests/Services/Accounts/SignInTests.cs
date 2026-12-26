using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Accounts;

[Collection(DatabaseCollection.Name)]
public sealed class SignInTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Wrong = "not the password";

    [DbFact]
    public async Task The_address_counts_without_upper_and_lower_case()
    {
        await app.AddPersonAsync("Bob");
        Assert.NotNull(await SignInAsync("Bob@example.com"));
        Assert.NotNull(await SignInAsync(" bob@EXAMPLE.com "));
    }

    [DbFact]
    public async Task After_five_wrong_passwords_the_right_one_waits_and_every_further_wait_is_twice_as_long()
    {
        var person = await app.AddPersonAsync("Guess");
        await FailAsync(person, 5);
        Assert.Null(await SignInAsync(person.Email));
        app.Clock.Move(TimeSpan.FromSeconds(61));

        await FailAsync(person, 1);
        app.Clock.Move(TimeSpan.FromSeconds(61));
        Assert.Null(await SignInAsync(person.Email));
        app.Clock.Move(TimeSpan.FromSeconds(60));
        Assert.NotNull(await SignInAsync(person.Email));

        // from the start again
        await FailAsync(person, 4);
        Assert.NotNull(await SignInAsync(person.Email));
    }

    [DbFact]
    public async Task Of_many_tries_at_the_same_moment_not_one_is_lost_and_not_one_is_free()
    {
        var person = await app.AddPersonAsync("Many");
        var tokens = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => SignInAsync(person.Email, Wrong)));
        Assert.All(tokens, Assert.Null);

        // five count, the other fifteen find the door closed
        var account = await AccountAsync(person);
        Assert.Equal(5, account.FailedSignIns);
        Assert.True(account.LockedUntil > app.Clock.GetUtcNow().UtcDateTime);
    }

    [DbFact]
    public async Task Wrong_passwords_and_wrong_codes_have_a_count_of_their_own()
    {
        var person = await app.AddPersonAsync("Codes");
        var until = app.Clock.GetUtcNow().UtcDateTime.AddMinutes(30);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedCodes, 9).SetProperty(x => x.CodesLockedUntil, until)));

        // too many wrong codes do not close the door for the password, and the right password gives no new tries at the code
        await FailAsync(person, 2);
        Assert.NotNull(await SignInAsync(person.Email));
        var account = await AccountAsync(person);
        Assert.Equal((0, 9), (account.FailedSignIns, account.FailedCodes));
        Assert.NotNull(account.CodesLockedUntil);
    }

    [DbFact]
    public async Task A_closed_account_and_an_unknown_address_get_nothing()
    {
        var person = await app.AddPersonAsync("Closed");
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Disabled, true)));
        Assert.Null(await SignInAsync(person.Email));
        Assert.Null(await SignInAsync("nobody@example.com"));
        Assert.Null(await SignInAsync("no address"));
        Assert.Null(await SignInAsync(null));
        Assert.Null(await SignInAsync(person.Email, new string('x', Limits.Password + 1)));
    }

    [DbFact]
    public async Task Whoever_still_owes_a_code_is_not_in()
    {
        var person = await app.AddPersonAsync("Half");
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.TwoFactorAt, DateTime.UtcNow)));
        var token = await SignInAsync(person.Email);
        Assert.NotNull(token);
        Assert.Null(await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token)));
    }

    [Theory]
    [InlineData(4, null)]
    [InlineData(5, 1)]
    [InlineData(6, 2)]
    [InlineData(7, 4)]
    [InlineData(10, 32)]
    [InlineData(11, 60)]
    [InlineData(1_000_000, 60)]
    public void The_wait_grows_up_to_an_hour(int failed, int? minutes) => Assert.Equal(minutes, PasswordGate.WaitAfter(failed)?.TotalMinutes);

    private async Task FailAsync(Person person, int times)
    {
        for (var i = 0; i < times; i++)
        {
            Assert.Null(await SignInAsync(person.Email, Wrong));
        }
    }

    private Task<Account> AccountAsync(Person person) => app.WithDbAsync(db => db.Accounts.SingleAsync(x => x.Id == person.Id));

    private Task<string?> SignInAsync(string? email, string password = TestApp.Password) =>
        app.WithAsync(sp => sp.GetRequiredService<SignInService>().SignInAsync(email, password, false, new ClientInfo("192.0.2.1", "test")));
}
