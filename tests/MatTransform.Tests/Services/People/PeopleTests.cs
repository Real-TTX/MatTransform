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
public sealed class PeopleTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Two_administrators_who_lower_each_other_at_the_same_moment_leave_one()
    {
        for (var round = 0; round < 5; round++)
        {
            await app.WithDbAsync(db => db.Accounts.ExecuteDeleteAsync());
            var (one, two) = (await app.AddPersonAsync("One", AppRole.Administrator), await app.AddPersonAsync("Two", AppRole.Administrator));
            var results = await Task.WhenAll(LowerAsync(one, two), LowerAsync(two, one));
            Assert.Equal(1, await app.WithDbAsync(db => db.Accounts.CountAsync(x => x.Role == AppRole.Administrator)));
            Assert.Single(results.OfType<ForbiddenException>()); // the second one no longer is one
        }
    }

    [DbFact]
    public async Task The_last_administrator_who_can_sign_in_stays()
    {
        await app.WithDbAsync(db => db.Accounts.ExecuteDeleteAsync());
        var (keeper, blocked) = (await app.AddPersonAsync("Keeper", AppRole.Administrator), await app.AddPersonAsync("Gone", AppRole.Administrator));
        await SaveAsync(keeper, blocked, disabled: true);
        await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(blocked, keeper, disabled: true));
        await Assert.ThrowsAsync<ForbiddenException>(() => PeopleAsync(people => people.DeleteAsync(blocked, keeper.Id)));
        await SaveAsync(keeper, blocked, disabled: false);
        await SaveAsync(keeper, blocked, disabled: true); // the other one may go again and again
    }

    [DbFact]
    public async Task Nobody_changes_the_own_rights_and_only_administrators_those_of_others()
    {
        var (admin, editor) = (await app.AddPersonAsync("Own", AppRole.Administrator), await app.AddPersonAsync("Editor", AppRole.Editor));
        foreach (var actor in new[] { admin, editor })
        {
            await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(actor, admin, AppRole.Viewer));
            await Assert.ThrowsAsync<ForbiddenException>(() => PeopleAsync(people => people.DeleteAsync(actor, admin.Id)));
            await Assert.ThrowsAsync<ForbiddenException>(() => PeopleAsync(people => people.NewPasswordAsync(actor, admin.Id)));
            await Assert.ThrowsAsync<ForbiddenException>(() => PeopleAsync(people => people.TurnOffTwoFactorAsync(actor, admin.Id, 1)));
        }

        await Assert.ThrowsAsync<ForbiddenException>(() => PeopleAsync(people => people.ListAsync(editor, null, 1)));
        await Assert.ThrowsAsync<NotFoundException>(() => PeopleAsync(people => people.GetAsync(admin, 4711)));
        await Assert.ThrowsAsync<NotFoundException>(() => PeopleAsync(people => people.DeleteAsync(admin, 4711)));
    }

    [DbFact]
    public async Task Whoever_is_blocked_or_removed_is_out_at_once()
    {
        var admin = await app.AddPersonAsync("Guard", AppRole.Administrator);
        var (blocked, removed) = (await app.AddPersonAsync("Blocked"), await app.AddPersonAsync("Removed"));
        using var first = await app.BrowserAsync(blocked);
        using var second = await app.BrowserAsync(removed);
        await SaveAsync(admin, blocked, disabled: true);
        await PeopleAsync(people => people.DeleteAsync(admin, removed.Id));
        Assert.StartsWith("/login", (await first.GetAsync("/about")).Location, StringComparison.Ordinal);
        Assert.StartsWith("/login", (await second.GetAsync("/about")).Location, StringComparison.Ordinal);

        await SaveAsync(admin, blocked, disabled: false);
        Assert.StartsWith("/login", (await first.GetAsync("/about")).Location, StringComparison.Ordinal); // the old sign-in does not come back to life
        using var again = await app.BrowserAsync(blocked);
        Assert.Null((await again.GetAsync("/about")).Location);
    }

    [DbFact]
    public async Task An_address_belongs_to_one_account_whatever_its_letters_look_like()
    {
        var admin = await app.AddPersonAsync("Address", AppRole.Administrator);
        await app.AddPersonAsync("Bob");
        var other = await app.AddPersonAsync("Other");
        var taken = await Assert.ThrowsAsync<RuleException>(() => SaveAsync(admin, other, email: "bob@EXAMPLE.com"));
        Assert.Equal(("Rule.EmailTaken", "Email"), (taken.Key, taken.Field));
        await SaveAsync(admin, other, email: "Other@Example.com"); // only the letters of the own one
        Assert.Equal("Other@Example.com", (await PersonAsync(admin, other)).Email);
    }

    [DbFact]
    public async Task Of_two_who_edit_the_same_person_the_second_one_is_told()
    {
        var (admin, person) = (await app.AddPersonAsync("Form", AppRole.Administrator), await app.AddPersonAsync("Twice"));
        var before = await PersonAsync(admin, person);
        await SaveAsync(admin, person, AppRole.Editor);
        await Assert.ThrowsAsync<ConflictException>(() => PeopleAsync(people => people.SaveAsync(admin, person.Id, new PersonInput("New", person.Email, AppRole.Viewer, false, before.Version))));
        Assert.Equal(("Twice", AppRole.Editor), (await PersonAsync(admin, person)) is var now ? (now.Name, now.Role) : default);
    }

    [DbFact]
    public async Task A_visit_is_seen_and_does_not_count_as_a_change()
    {
        var (admin, person) = (await app.AddPersonAsync("Watch", AppRole.Administrator), await app.AddPersonAsync("Visit"));
        var before = await PersonAsync(admin, person);
        Assert.Null(before.LastSeenAt);
        using var browser = await app.BrowserAsync(person);
        app.Clock.Move(TimeSpan.FromMinutes(6));
        await browser.GetAsync("/about");
        await browser.PressAsync("/about", "Abmelden");
        var after = await PersonAsync(admin, person);
        Assert.Equal(app.Clock.GetUtcNow().UtcDateTime, after.LastSeenAt!.Value, TimeSpan.FromMinutes(1));
        Assert.Equal(before.Version, after.Version);
    }

    [DbFact]
    public async Task People_are_found_by_a_part_of_name_or_address_and_signs_mean_themselves()
    {
        var admin = await app.AddPersonAsync("Finder", AppRole.Administrator);
        await app.AddPersonAsync("Lindvogel_Anna");
        await app.AddPersonAsync("Lindvogel-Berta");
        Assert.Equal(["Lindvogel_Anna", "Lindvogel-Berta"], await FindAsync("lindVOGEL"));
        Assert.Equal(["Lindvogel_Anna"], await FindAsync("l_"));
        Assert.Equal(["Lindvogel-Berta"], await FindAsync("berta@"));
        Assert.Empty(await FindAsync("%"));

        async Task<IEnumerable<string>> FindAsync(string word) =>
            (await app.WithAsync(sp => sp.GetRequiredService<PeopleService>().ListAsync(admin, word, 1))).Rows.Select(row => row.Name).Order(StringComparer.Ordinal).Reverse();
    }

    [DbFact]
    public async Task Every_change_of_a_person_stands_in_the_log()
    {
        var (admin, person) = (await app.AddPersonAsync("Writer", AppRole.Administrator), await app.AddPersonAsync("Subject"));
        var now = await PersonAsync(admin, person);
        await PeopleAsync(people => people.SaveAsync(admin, person.Id, new PersonInput("Renamed", "renamed@example.com", AppRole.Checker, true, now.Version)));
        await SaveAsync(admin, person, AppRole.Checker, name: "Renamed", email: "renamed@example.com");
        await PeopleAsync(people => people.NewPasswordAsync(admin, person.Id));
        await PeopleAsync(people => people.DeleteAsync(admin, person.Id));
        Assert.Equal(
            [
                "PersonChanged: Subject, Renamed", "EmailChanged: Subject@example.com, renamed@example.com", "RoleChanged: Renamed, Checker", "PersonDisabled: Renamed", "PersonEnabled: Renamed",
                "PasswordLinkMade: Renamed", "PersonDeleted: Renamed",
            ],
            (await app.LogAsync()).Where(line => line.AccountId == admin.Id).Select(line => $"{line.Action}: {string.Join(", ", line.Values)}"));
    }

    [DbFact]
    public async Task Somebody_is_removed_while_passwords_and_codes_are_being_tried()
    {
        var admin = await app.AddPersonAsync("Remover", AppRole.Administrator);
        for (var round = 0; round < 8; round++)
        {
            var person = await app.AddPersonAsync("Tried" + round);
            await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.TwoFactorAt, DateTime.UtcNow)));
            var half = await app.WithAsync(async sp => await sp.GetRequiredService<SessionService>().FindHalfAsync(await SignInAsync(person, TestApp.Password)));
            if (round % 2 == 0)
            {
                await app.WithDbAsync(db => db.Tries.Where(x => x.AccountId == person.Id).ExecuteDeleteAsync()); // nobody has tried anything yet
            }

            var tries = Enumerable.Range(0, 8).Select(i => i % 2 == 0 ? SignInAsync(person, i == 0 ? TestApp.Password : "wrong") : CodeAsync(half!)).ToList();
            await PeopleAsync(people => people.DeleteAsync(admin, person.Id));
            await Task.WhenAll(tries); // a try is right or wrong, and never an error
        }

        Assert.Equal(0, await app.WithDbAsync(db => db.Accounts.CountAsync(x => x.Name.StartsWith("Tried"))));

        async Task<string?> CodeAsync(HalfSession half)
        {
            try
            {
                return await app.WithAsync(sp => sp.GetRequiredService<TwoFactorService>().SignInAsync(half, "000000"));
            }
            catch (RuleException)
            {
                return null;
            }
        }
    }

    [DbFact]
    public async Task Whoever_is_blocked_in_the_middle_of_a_change_does_not_finish_it()
    {
        var (admin, person) = (await app.AddPersonAsync("Late", AppRole.Administrator), await app.AddPersonAsync("Safe"));
        await InviteAsync("waits@example.com");
        var invitation = await app.WithDbAsync(db => db.Invitations.Where(x => x.Email == "waits@example.com").Select(x => x.Id).SingleAsync());
        List<Task> changes = [];
        await app.WithDbAsync(async db =>
        {
            await using var work = await db.Database.BeginTransactionAsync();
            await PeopleLock.HoldAsync(db, CancellationToken.None);
            changes = [SaveAsync(admin, person, AppRole.Administrator), PeopleAsync(people => people.DeleteAsync(admin, person.Id)), InviteAsync("accomplice@example.com"),
                app.WithAsync(sp => sp.GetRequiredService<InvitationService>().WithdrawAsync(admin, invitation))];
            await db.Accounts.Where(x => x.Id == admin.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Disabled, true));
            await work.CommitAsync();
            return 0;
        });
        foreach (var change in changes)
        {
            await Assert.ThrowsAsync<ForbiddenException>(() => change);
        }

        Assert.Equal(AppRole.Viewer, await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).Select(x => x.Role).SingleAsync()));
        Assert.Equal(["waits@example.com"], await app.WithDbAsync(db => db.Invitations.Select(x => x.Email).ToListAsync()));

        Task InviteAsync(string email) => app.WithAsync(sp => sp.GetRequiredService<InvitationService>().InviteAsync(admin, "Somebody", email, AppRole.Administrator));
    }

    [DbFact]
    public async Task What_somebody_has_done_stays_in_the_log_when_the_account_is_gone()
    {
        var (admin, other) = (await app.AddPersonAsync("Stays", AppRole.Administrator), await app.AddPersonAsync("Leaves", AppRole.Administrator));
        var person = await app.AddPersonAsync("Made");
        await SaveAsync(other, person, AppRole.Editor);
        await PeopleAsync(people => people.DeleteAsync(admin, other.Id));
        var line = Assert.Single(await app.LogAsync(), line => line.Action == LogAction.RoleChanged && line.Values[0] == "Made");
        Assert.Equal((null, "Leaves"), (line.AccountId, line.ActorName));
    }

    private Task<Exception?> LowerAsync(Person actor, Person other) => Record.ExceptionAsync(() => SaveAsync(actor, other, AppRole.Viewer))!;

    private async Task SaveAsync(Person actor, Person person, AppRole? role = null, bool disabled = false, string? name = null, string? email = null)
    {
        var version = await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).Select(x => x.Version).SingleAsync());
        await PeopleAsync(people => people.SaveAsync(actor, person.Id, new PersonInput(name ?? person.Name, email ?? person.Email, role ?? person.Role, disabled, version)));
    }

    private Task<string?> SignInAsync(Person person, string password) =>
        app.WithAsync(sp => sp.GetRequiredService<SignInService>().SignInAsync(person.Email, password, false, new ClientInfo(null, null)));

    private Task<PersonView> PersonAsync(Person actor, Person person) => app.WithAsync(sp => sp.GetRequiredService<PeopleService>().GetAsync(actor, person.Id));

    private Task PeopleAsync(Func<PeopleService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<PeopleService>()));
}
