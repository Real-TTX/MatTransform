using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.People;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Accounts;

[Collection(DatabaseCollection.Name)]
public sealed class TwoFactorTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly ClientInfo Client = new(null, "test");

    [Theory] // from RFC 6238, the last six digits
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1234567890, "005924")]
    [InlineData(20000000000, "353130")]
    public void The_codes_are_those_of_the_standard(long seconds, string code)
    {
        const string key = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var now = DateTime.UnixEpoch.AddSeconds(seconds);
        Assert.Equal(code, Totp.CodeAt(key, Totp.StepOf(now)));
        Assert.Equal(Totp.StepOf(now), Totp.Check(key, code, 0, now));
        Assert.NotNull(Totp.Check(key, code, 0, now.AddSeconds(30)));
        Assert.NotNull(Totp.Check(key, code, 0, now.AddSeconds(-30)));
        Assert.Null(Totp.Check(key, code, 0, now.AddSeconds(61)));
        Assert.Null(Totp.Check(key, code, Totp.StepOf(now), now));
    }

    [Fact]
    public void A_new_key_has_160_bits() => Assert.All(Enumerable.Range(0, 20).Select(_ => Totp.NewKey()), key => Assert.Matches("^[A-Z2-7]{32}$", key));

    [DbFact]
    public async Task It_is_on_only_after_the_first_code_and_the_sign_in_asks_for_one_then()
    {
        var person = await app.AddPersonAsync("Setup");
        var session = await SessionAsync(person);
        await RunAsync(service => service.BeginAsync(session, null));
        Assert.False((await ViewAsync(session)).On);
        Assert.Equal("Rule.CodeWrong", (await Assert.ThrowsAsync<RuleException>(() => WithAsync(service => service.FinishAsync(session, "000000")))).Key);
        Assert.NotNull(await SessionAsync(person)); // still without a code

        var key = (await WithAsync(service => service.SetupAsync(session)))!;
        Assert.Contains(key.Key, key.Address, StringComparison.Ordinal);
        var codes = await WithAsync(service => service.FinishAsync(session, CodeOf(key.Key)));
        Assert.Equal((10, 10), (codes.Count, codes.Distinct().Count()));
        Assert.Equal(new TwoFactorView(true, 10, false), await ViewAsync(session));
        Assert.Null(await WithAsync(service => service.SetupAsync(session))); // the key is never shown again

        var half = await HalfAsync(person);
        await RefusedAsync(half, codes[0] + "x");
        app.Clock.Move(TimeSpan.FromSeconds(30));
        var token = await SignInAsync(half, CodeOf(key.Key));
        Assert.Equal(person.Id, (await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token)))!.Person.Id);
    }

    [DbFact]
    public async Task A_code_works_once_and_so_does_a_recovery_code()
    {
        var person = await app.AddPersonAsync("Once");
        var (key, codes) = await TurnOnAsync(person);
        app.Clock.Move(TimeSpan.FromSeconds(30));
        var code = CodeOf(key);
        Assert.NotNull(await SignInAsync(await HalfAsync(person), $" {code[..3]} {code[3..]} "));
        await RefusedAsync(await HalfAsync(person), code);

        Assert.NotNull(await SignInAsync(await HalfAsync(person), codes[3].ToUpperInvariant().Replace("-", " ", StringComparison.Ordinal)));
        await RefusedAsync(await HalfAsync(person), codes[3]);
        Assert.Equal(9, (await ViewAsync(await SessionAsync(person, codes[4]))).CodesLeft + 1);
    }

    [DbFact]
    public async Task Wrong_codes_lock_and_the_right_password_does_not_give_new_tries()
    {
        var person = await app.AddPersonAsync("Digits");
        var (key, codes) = await TurnOnAsync(person);
        var half = await HalfAsync(person);
        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Record.ExceptionAsync(() => SignInAsync(half, $"12345{i % 10}"))));
        Assert.Equal(5, answers.Count(answer => answer is RuleException { Key: "Rule.CodeWrong" }));
        Assert.Equal(7, answers.Count(answer => answer is RuleException { Key: "Rule.Wait" }));

        app.Clock.Move(TimeSpan.FromSeconds(30));
        half = await HalfAsync(person);
        Assert.Equal("Rule.Wait", (await Assert.ThrowsAsync<RuleException>(() => SignInAsync(half, CodeOf(key)))).Key);
        Assert.Equal("Rule.Wait", (await Assert.ThrowsAsync<RuleException>(() => SignInAsync(half, codes[0]))).Key);
        app.Clock.Move(TimeSpan.FromSeconds(61));
        Assert.NotNull(await SignInAsync(half, CodeOf(key)));
        Assert.Contains(await app.LogAsync(), line => line is { Action: LogAction.CodesLocked, Level: Severity.Warning } && line.Values[0] == person.Email);
    }

    [DbFact]
    public async Task Fifteen_minutes_after_the_password_it_is_asked_for_again()
    {
        var person = await app.AddPersonAsync("Later");
        var session = await SessionAsync(person);
        Assert.False((await ViewAsync(session)).NeedsPassword);
        app.Clock.Move(TimeSpan.FromMinutes(16));
        Assert.True((await ViewAsync(session)).NeedsPassword);
        var refused = await Assert.ThrowsAsync<RuleException>(() => RunAsync(service => service.BeginAsync(session, "wrong password")));
        Assert.Equal(("Rule.PasswordWrong", "Password"), (refused.Key, refused.Field));
        Assert.Null(await WithAsync(service => service.SetupAsync(session)));
        await RunAsync(service => service.BeginAsync(session, TestApp.Password));
        Assert.False((await ViewAsync(session)).NeedsPassword);
    }

    [DbFact]
    public async Task A_key_that_waits_belongs_to_one_session_and_not_for_long()
    {
        var person = await app.AddPersonAsync("Waiting");
        var (here, there) = (await SessionAsync(person), await SessionAsync(person));
        await RunAsync(service => service.BeginAsync(here, null));
        Assert.NotNull(await WithAsync(service => service.SetupAsync(here)));
        Assert.Null(await WithAsync(service => service.SetupAsync(there)));
        app.Clock.Move(TimeSpan.FromMinutes(16));
        Assert.Null(await WithAsync(service => service.SetupAsync(here)));
        Assert.Equal("Rule.KeyOver", (await Assert.ThrowsAsync<RuleException>(() => WithAsync(service => service.FinishAsync(here, "123456")))).Key);
    }

    [DbFact]
    public async Task Turning_it_on_or_off_signs_out_everywhere_else()
    {
        var person = await app.AddPersonAsync("Devices");
        var other = await SessionAsync(person);
        var (_, codes) = await TurnOnAsync(person);
        Assert.False(await IsOpenAsync(other));

        var here = await SessionAsync(person, codes[0]);
        var there = await SessionAsync(person, codes[1]);
        await RunAsync(service => service.TurnOffAsync(here, null));
        Assert.True(await IsOpenAsync(here));
        Assert.False(await IsOpenAsync(there));
        Assert.Equal(new TwoFactorView(false, 0, false), await ViewAsync(here));
        await Assert.ThrowsAsync<ConflictException>(() => RunAsync(service => service.TurnOffAsync(here, null)));
        Assert.Equal([LogAction.TwoFactorOn, LogAction.RecoveryCodeUsed, LogAction.RecoveryCodeUsed, LogAction.TwoFactorOff], (await app.LogAsync()).Where(line => line.AccountId == person.Id).Select(line => line.Action));
    }

    [DbFact]
    public async Task New_recovery_codes_replace_the_old_ones()
    {
        var person = await app.AddPersonAsync("Renew");
        var (_, old) = await TurnOnAsync(person);
        var session = await SessionAsync(person, old[0]);
        var fresh = await WithAsync(service => service.RenewCodesAsync(session, null));
        await RefusedAsync(await HalfAsync(person), old[1]);
        Assert.NotNull(await SignInAsync(await HalfAsync(person), fresh[1]));
    }

    [DbFact]
    public async Task An_administrator_helps_whoever_has_lost_the_phone()
    {
        var (admin, person) = (await app.AddPersonAsync("Helper", AppRole.Administrator), await app.AddPersonAsync("Lost"));
        await TurnOnAsync(person);
        var half = await HalfAsync(person);
        await app.WithAsync(sp => sp.GetRequiredService<PeopleService>().TurnOffTwoFactorAsync(admin, person.Id, 1));
        Assert.Null(await SignInAsync(half, "123456")); // from the beginning, without a code
        Assert.False((await ViewAsync(await SessionAsync(person))).On);
        Assert.Equal(0, await app.WithDbAsync(db => db.RecoveryCodes.CountAsync(x => x.AccountId == person.Id)));
    }

    [DbFact]
    public async Task The_database_shows_neither_the_key_nor_the_codes()
    {
        var person = await app.AddPersonAsync("Closed");
        var (key, codes) = await TurnOnAsync(person);
        var stored = await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).Select(x => x.TwoFactorSecret).SingleAsync());
        Assert.DoesNotContain(key, stored, StringComparison.Ordinal);
        Assert.False(await app.WithDbAsync(db => db.RecoveryCodes.AnyAsync(x => x.CodeHash == System.Text.Encoding.UTF8.GetBytes(codes[0]))));
    }

    private string CodeOf(string key) => Totp.CodeAt(key, Totp.StepOf(app.Clock.GetUtcNow().UtcDateTime));

    private async Task<(string Key, IReadOnlyList<string> Codes)> TurnOnAsync(Person person)
    {
        var session = await SessionAsync(person);
        await RunAsync(service => service.BeginAsync(session, null));
        var key = (await WithAsync(service => service.SetupAsync(session)))!.Key;
        return (key, await WithAsync(service => service.FinishAsync(session, CodeOf(key))));
    }

    private Task<string?> PasswordAsync(Person person) => app.WithAsync(sp => sp.GetRequiredService<SignInService>().SignInAsync(person.Email, TestApp.Password, false, Client));

    private async Task<HalfSession> HalfAsync(Person person)
    {
        var token = await PasswordAsync(person);
        return (await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindHalfAsync(token)))!;
    }

    private async Task<Session> SessionAsync(Person person, string? code = null)
    {
        var token = code is null ? await PasswordAsync(person) : await SignInAsync(await HalfAsync(person), code);
        return (await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token)))!;
    }

    private Task<string?> SignInAsync(HalfSession half, string code) => WithAsync(service => service.SignInAsync(half, code));

    private async Task RefusedAsync(HalfSession half, string code) => Assert.Equal("Rule.CodeWrong", (await Assert.ThrowsAsync<RuleException>(() => SignInAsync(half, code))).Key);

    private Task<bool> IsOpenAsync(Session session) => app.WithDbAsync(db => db.Sessions.AnyAsync(x => x.Id == session.Id));

    private Task<TwoFactorView> ViewAsync(Session session) => WithAsync(service => service.GetAsync(session));

    private Task<T> WithAsync<T>(Func<TwoFactorService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<TwoFactorService>()));

    private Task RunAsync(Func<TwoFactorService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<TwoFactorService>()));
}
