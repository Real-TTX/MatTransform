using System.Diagnostics;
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
        var count = await TriesAsync(person);
        Assert.Equal(5, count.FailedSignIns);
        Assert.True(count.LockedUntil > app.Clock.GetUtcNow().UtcDateTime);
    }

    [DbFact]
    public async Task Many_tries_at_an_account_wait_no_longer_than_tries_at_none()
    {
        var person = await app.AddPersonAsync("Crowd");
        await SlowestAsync("nobody@example.com"); // the first one warms up
        var unknown = await SlowestAsync("nobody@example.com");
        var known = await SlowestAsync(person.Email);
        Assert.True(known < (unknown * 1.5) + TimeSpan.FromMilliseconds(300), $"{known.TotalMilliseconds:0} ms instead of {unknown.TotalMilliseconds:0} ms");
    }

    [DbFact]
    public async Task A_stranger_who_mistypes_a_password_leaves_no_trace_in_the_account()
    {
        var person = await app.AddPersonAsync("Trace");
        var before = await AccountAsync(person);
        app.Clock.Move(TimeSpan.FromMinutes(1));
        await FailAsync(person, 2);
        var after = await AccountAsync(person);
        Assert.Equal((before.Version, before.UpdateDate, before.UpdateUserId), (after.Version, after.UpdateDate, after.UpdateUserId));
        Assert.Equal(2, (await TriesAsync(person)).FailedSignIns);
    }

    [DbFact]
    public async Task A_password_that_is_changed_at_the_same_moment_is_the_old_one_at_once()
    {
        var person = await app.AddPersonAsync("Moment");
        Task<string?>? late = null;
        await app.WithDbAsync(async db =>
        {
            await using var work = await db.Database.BeginTransactionAsync();
            await db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.PasswordHash, Passwords.Hash("Another-1-Password")));
            late = SignInAsync(person.Email);
            while (await db.Database.SqlQuery<int>($"select count(*)::int as \"Value\" from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'").SingleAsync() == 0)
            {
                Assert.False(late.IsCompleted);
                await Task.Delay(20);
            }

            await work.CommitAsync();
            return 0;
        });
        Assert.Null(await late!);
    }

    [DbFact]
    public async Task Wrong_passwords_and_wrong_codes_have_a_count_of_their_own()
    {
        var person = await app.AddPersonAsync("Codes");
        var until = app.Clock.GetUtcNow().UtcDateTime.AddMinutes(30);
        await FailAsync(person, 1);
        await app.WithDbAsync(db => db.Tries.Where(x => x.AccountId == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedCodes, 9).SetProperty(x => x.CodesLockedUntil, until)));

        // too many wrong codes do not close the door for the password, and the right password gives no new tries at the code
        await FailAsync(person, 2);
        Assert.NotNull(await SignInAsync(person.Email));
        var count = await TriesAsync(person);
        Assert.Equal((0, 9), (count.FailedSignIns, count.FailedCodes));
        Assert.NotNull(count.CodesLockedUntil);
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

    private Task<AccountTries> TriesAsync(Person person) => app.WithDbAsync(db => db.Tries.SingleAsync(x => x.AccountId == person.Id));

    /// <summary>The longest of twenty tries at the same moment.</summary>
    private async Task<TimeSpan> SlowestAsync(string email) => (await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
    {
        var started = Stopwatch.GetTimestamp();
        Assert.Null(await SignInAsync(email, Wrong));
        return Stopwatch.GetElapsedTime(started);
    }))).Max();

    private Task<string?> SignInAsync(string? email, string password = TestApp.Password) =>
        app.WithAsync(sp => sp.GetRequiredService<SignInService>().SignInAsync(email, password, false, new ClientInfo("192.0.2.1", "test")));
}
