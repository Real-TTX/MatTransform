using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.People;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.People;

[Collection(DatabaseCollection.Name)]
public sealed class InvitationTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly ClientInfo Client = new(null, "test");

    [DbFact]
    public async Task An_invitation_brings_somebody_in_once_with_the_role_it_names()
    {
        var before = (await app.LogAsync()).Count;
        var token = await InviteAsync("ada@example.com", AppRole.Editor);
        Assert.Equal(new InvitationView("ada@example.com", "Ada Beispiel"), await FindAsync(token));
        Assert.NotNull(await FindAsync(token)); // looking does not use it up

        var opened = await AcceptAsync(token);
        var person = (await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(opened)))!.Person;
        Assert.Equal(("Ada", "ada@example.com", AppRole.Editor, Languages.English), (person.Name, person.Email, person.Role, person.Language));
        Assert.Null(await FindAsync(token));
        await Assert.ThrowsAsync<NotFoundException>(() => AcceptAsync(token));
        Assert.Equal([LogAction.Invited, LogAction.Joined], (await app.LogAsync()).Skip(before).Where(line => line.ActorName == "Ada" || line.Values.Contains("ada@example.com")).Select(line => line.Action));
    }

    [DbFact]
    public async Task Of_two_clicks_at_the_same_moment_one_makes_the_account()
    {
        var token = await InviteAsync("double@example.com");
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Record.ExceptionAsync(() => AcceptAsync(token))));
        Assert.Single(results, result => result is null);
        Assert.Equal(1, await app.WithDbAsync(db => db.Accounts.CountAsync(x => x.EmailKey == "double@example.com")));
    }

    [DbFact]
    public async Task Inviting_once_more_replaces_the_link_and_the_letters_of_the_address_do_not_matter()
    {
        var first = await InviteAsync("cleo@example.com");
        var second = await InviteAsync("Cleo@Example.com", AppRole.Viewer);
        Assert.Null(await FindAsync(first));
        Assert.Equal("Cleo@Example.com", (await FindAsync(second))!.Email);
        Assert.Equal(1, await app.WithDbAsync(db => db.Invitations.CountAsync(x => x.EmailKey == "cleo@example.com")));
    }

    [DbFact]
    public async Task Two_who_invite_the_same_address_at_the_same_moment_do_not_stand_in_each_others_way()
    {
        var tokens = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => InviteAsync("crowd@example.com")));
        var good = 0;
        foreach (var token in tokens)
        {
            good += await FindAsync(token) is null ? 0 : 1;
        }

        Assert.Equal(1, good);
    }

    [DbFact]
    public async Task Whoever_has_an_account_is_not_invited()
    {
        await app.AddPersonAsync("Bob");
        var refused = await Assert.ThrowsAsync<RuleException>(() => InviteAsync("BOB@example.com"));
        Assert.Equal(("Rule.EmailTaken", "Email"), (refused.Key, refused.Field));
    }

    [DbFact]
    public async Task A_link_ends_after_a_week_or_when_it_is_withdrawn()
    {
        var (old, withdrawn) = (await InviteAsync("old@example.com"), await InviteAsync("withdrawn@example.com"));
        var admin = await AdminAsync();
        var id = await app.WithDbAsync(db => db.Invitations.Where(x => x.Email == "withdrawn@example.com").Select(x => x.Id).SingleAsync());
        await app.WithAsync(sp => sp.GetRequiredService<InvitationService>().WithdrawAsync(admin, id));
        Assert.Null(await FindAsync(withdrawn));
        await Assert.ThrowsAsync<NotFoundException>(() => app.WithAsync(sp => sp.GetRequiredService<InvitationService>().WithdrawAsync(admin, id)));

        app.Clock.Move(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        Assert.NotNull(await FindAsync(old));
        app.Clock.Move(TimeSpan.FromMinutes(2));
        Assert.Null(await FindAsync(old));
        await Assert.ThrowsAsync<NotFoundException>(() => AcceptAsync(old));
        Assert.True(Assert.Single(await app.WithAsync(sp => sp.GetRequiredService<InvitationService>().ListAsync(admin, "old@")), line => line.Email == "old@example.com").Expired);
    }

    [DbFact]
    public async Task A_weak_password_or_a_wrong_token_makes_no_account()
    {
        var token = await InviteAsync("weak@example.com");
        Assert.Equal("Password", (await Assert.ThrowsAsync<RuleException>(() => AcceptAsync(token, "short"))).Field);
        Assert.Equal("Password", (await Assert.ThrowsAsync<RuleException>(() => AcceptAsync(token, "weak@example.com"))).Field);
        Assert.NotNull(await FindAsync(token));
        foreach (var wrong in new[] { null, "", "nonsense" })
        {
            Assert.Null(await FindAsync(wrong));
            await Assert.ThrowsAsync<NotFoundException>(() => AcceptAsync(wrong));
        }
    }

    [DbFact]
    public async Task Only_administrators_invite()
    {
        var editor = await app.AddPersonAsync("Eager", AppRole.Editor);
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<InvitationService>().InviteAsync(editor, "X", "x@example.com", AppRole.Viewer)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<InvitationService>().ListAsync(editor, null)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<InvitationService>().MakeLinkAsync(editor, 1)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<InvitationService>().WithdrawAsync(editor, 1)));
        var admin = await AdminAsync();
        Assert.Equal("Role", (await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(sp => sp.GetRequiredService<InvitationService>().InviteAsync(admin, "X", "x@example.com", (AppRole)9)))).Field);
    }

    private Task<Person> AdminAsync() => app.AddPersonAsync("Host" + Guid.NewGuid().ToString("N")[..6], AppRole.Administrator);

    /// <returns>The token out of the link that is shown once.</returns>
    private async Task<string> InviteAsync(string email, AppRole role = AppRole.Checker)
    {
        var admin = await AdminAsync();
        var made = await app.WithAsync(sp => sp.GetRequiredService<InvitationService>().InviteAsync(admin, "Ada Beispiel", email, role));
        return made.Path!["/invitation/".Length..];
    }

    private Task<InvitationView?> FindAsync(string? token) => app.WithAsync(sp => sp.GetRequiredService<InvitationService>().FindAsync(token));

    private Task<string> AcceptAsync(string? token, string password = TestApp.Password) =>
        app.WithAsync(sp => sp.GetRequiredService<InvitationService>().AcceptAsync(token, "Ada", password, Languages.English, Client));
}
