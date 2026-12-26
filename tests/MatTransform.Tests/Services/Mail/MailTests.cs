using System.Text.Json;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.People;
using MatTransform.Infrastructure.Settings;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Mail;

[Collection(DatabaseCollection.Name)]
public sealed class MailTests(TestApp app) : IClassFixture<TestApp>, IAsyncLifetime
{
    private static readonly MailInput Input = new(" smtp.example.com ", 587, "post", "secret of the post", "prices@example.com");
    private Person _admin = null!;

    public async Task InitializeAsync()
    {
        if (TestDatabases.Missing is null)
        {
            app.Mail.Trouble = null;
            _admin = await app.AddPersonAsync("Admin" + Guid.NewGuid().ToString("N")[..6], AppRole.Administrator);
            await RunAsync(mail => mail.DisconnectAsync(_admin));
            await app.WithDbAsync(db => db.Log.ExecuteDeleteAsync());
            await app.WithDbAsync(db => db.Jobs.ExecuteDeleteAsync());
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [DbFact]
    public async Task A_server_is_saved_once_a_mail_has_got_out_and_its_password_is_not_readable()
    {
        await RunAsync(mail => mail.SaveAsync(_admin, Input));
        Assert.Equal(new MailServer("smtp.example.com", 587, "post", "secret of the post", "prices@example.com"), app.Mail.Last);
        Assert.Equal("Mail ist verbunden", Assert.Single(app.Mail.To(_admin.Email)).Subject);
        Assert.Equal(new MailView(new MailServer("smtp.example.com", 587, "post", null, "prices@example.com"), true, false, 0), await ViewAsync());

        var stored = (await app.WithDbAsync(db => db.Settings.SingleAsync())).Mail!;
        Assert.DoesNotContain("secret", stored, StringComparison.Ordinal);
        Assert.Equal("smtp.example.com", JsonDocument.Parse(stored).RootElement.GetProperty("Host").GetString());
    }

    [DbTheory]
    [InlineData(MailTrouble.Server, "Host")]
    [InlineData(MailTrouble.Certificate, "Host")]
    [InlineData(MailTrouble.SignIn, "Password")]
    [InlineData(MailTrouble.Sender, "From")]
    [InlineData(MailTrouble.Refused, null)]
    public async Task A_server_that_takes_no_mail_is_not_saved_and_the_field_says_why(MailTrouble trouble, string? field)
    {
        app.Mail.Trouble = trouble;
        var refused = await Assert.ThrowsAsync<RuleException>(() => RunAsync(mail => mail.SaveAsync(_admin, Input)));
        Assert.Equal(("MailTrouble." + trouble, field), (refused.Key, refused.Field));
        Assert.Null((await ViewAsync()).Server);
    }

    [DbTheory]
    [InlineData("Host", " ", 25, null, null, "a@example.com")]
    [InlineData("Host", "smtp example", 25, null, null, "a@example.com")]
    [InlineData("Host", "https://smtp.example.com", 25, null, null, "a@example.com")]
    [InlineData("Port", "smtp.example.com", null, null, null, "a@example.com")]
    [InlineData("Port", "smtp.example.com", 65536, null, null, "a@example.com")]
    [InlineData("Password", "smtp.example.com", 25, "post", null, "a@example.com")]
    [InlineData("From", "smtp.example.com", 25, null, null, "nonsense")]
    public async Task What_cannot_be_right_is_refused_before_anything_is_sent(string field, string host, int? port, string? user, string? password, string from)
    {
        Assert.Equal(field, (await Assert.ThrowsAsync<RuleException>(() => RunAsync(mail => mail.SaveAsync(_admin, new MailInput(host, port, user, password, from))))).Field);
        Assert.Empty(app.Mail.To(_admin.Email));
    }

    [DbFact]
    public async Task The_stored_password_goes_to_no_other_server()
    {
        await RunAsync(mail => mail.SaveAsync(_admin, Input));
        await RunAsync(mail => mail.SaveAsync(_admin, Input with { Password = "", From = "other@example.com" }));
        Assert.Equal("secret of the post", app.Mail.Last!.Password);
        foreach (var moved in new[] { Input with { Password = null, Host = "smtp.example.org" }, Input with { Password = null, Port = 25 }, Input with { Password = null, User = "other" } })
        {
            Assert.Equal("Rule.MailPassword", (await Assert.ThrowsAsync<RuleException>(() => RunAsync(mail => mail.SaveAsync(_admin, moved)))).Key);
        }

        await RunAsync(mail => mail.SaveAsync(_admin, Input with { User = "" }));
        Assert.Equal((null, null), (app.Mail.Last!.User, app.Mail.Last.Password));
        Assert.False((await ViewAsync()).HasPassword);
    }

    [DbFact]
    public async Task A_mail_that_does_not_get_out_is_tried_again_and_goes_out_when_the_server_is_back()
    {
        await RunAsync(mail => mail.SaveAsync(_admin, Input));
        var person = await ChangedPasswordAsync();
        app.Mail.Trouble = MailTrouble.Server;
        foreach (var pause in new[] { 0, 11, 61, 301 })
        {
            app.Clock.Move(TimeSpan.FromSeconds(pause));
            await app.WorkAsync();
        }

        var job = Assert.Single(await JobsAsync());
        Assert.Equal((JobState.Waiting, 4, "Server"), (job.State, job.Attempt, job.Error));
        Assert.Equal(1, (await ViewAsync()).Waiting);

        app.Mail.Trouble = null;
        await RunAsync(mail => mail.TryAsync(_admin)); // the half hour until the next try is not waited for
        await app.WorkAsync();
        Assert.Single(app.Mail.To(person.Email));
        Assert.Equal(0, (await ViewAsync()).Waiting);
    }

    [DbFact]
    public async Task After_ten_tries_it_gives_up_and_the_log_says_so()
    {
        await RunAsync(mail => mail.SaveAsync(_admin, Input));
        var person = await ChangedPasswordAsync();
        app.Mail.Trouble = MailTrouble.SignIn;
        for (var i = 0; i < 12; i++)
        {
            await app.WorkAsync();
            app.Clock.Move(TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1));
        }

        Assert.Equal((JobState.Failed, 10), Assert.Single(await JobsAsync()) is var job ? (job.State, job.Attempt) : default);
        var line = Assert.Single(await app.LogAsync(), line => line.Action == LogAction.MailFailed && line.Values[0] == person.Email);
        Assert.Equal((Severity.Error, "SignIn", null), (line.Level, line.Values[1], line.ActorName));
        Assert.Equal(1, (await ViewAsync()).Waiting);
    }

    [DbFact]
    public async Task An_address_the_server_does_not_know_is_not_tried_again_and_the_connection_stays_fine()
    {
        await RunAsync(mail => mail.SaveAsync(_admin, Input));
        await ChangedPasswordAsync();
        app.Mail.Trouble = MailTrouble.Recipient;
        await app.WorkAsync();
        Assert.Equal((JobState.Failed, 1), Assert.Single(await JobsAsync()) is var job ? (job.State, job.Attempt) : default);
        Assert.Equal(0, (await ViewAsync()).Waiting);
    }

    [DbFact]
    public async Task A_waiting_mail_shows_nothing_of_its_link_in_the_database()
    {
        await RunAsync(mail => mail.SaveAsync(_admin, Input));
        await app.WithAsync(sp => sp.GetRequiredService<SettingService>().SaveAddressAsync(_admin, TestApp.PublicUrl));
        await app.WithAsync(sp => sp.GetRequiredService<InvitationService>().InviteAsync(_admin, "Ada <b>Beispiel</b>", "mailed@example.com", AppRole.Viewer));
        var payload = Assert.Single(await JobsAsync()).Payload!;
        Assert.DoesNotContain("invitation", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("mailed", payload, StringComparison.Ordinal);

        await app.WorkAsync();
        var letter = Assert.Single(app.Mail.To("mailed@example.com"));
        Assert.Equal($"{_admin.Name} lädt dich zu MatTransform ein", letter.Subject);
        Assert.StartsWith("/invitation/", FakeMail.PathIn(letter, TestApp.PublicUrl), StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", letter.Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Without_a_server_no_mail_waits_and_disconnecting_drops_those_that_do()
    {
        await ChangedPasswordAsync();
        Assert.Empty(await JobsAsync());
        await RunAsync(mail => mail.SaveAsync(_admin, Input));
        await ChangedPasswordAsync();
        Assert.Single(await JobsAsync());
        await RunAsync(mail => mail.DisconnectAsync(_admin));
        Assert.Empty(await JobsAsync());
        Assert.Null((await ViewAsync()).Server);
        await Assert.ThrowsAsync<NotFoundException>(() => RunAsync(mail => mail.TryAsync(_admin)));
        Assert.Equal([LogAction.MailConnected, LogAction.MailDisconnected], (await app.LogAsync()).Where(line => line.AccountId == _admin.Id).Select(line => line.Action));
    }

    [DbFact]
    public async Task Only_administrators_see_and_change_the_connection()
    {
        var editor = await app.AddPersonAsync("Editor" + Guid.NewGuid().ToString("N")[..6], AppRole.Editor);
        await Assert.ThrowsAsync<ForbiddenException>(() => RunAsync(mail => mail.GetAsync(editor)));
        await Assert.ThrowsAsync<ForbiddenException>(() => RunAsync(mail => mail.SaveAsync(editor, Input)));
        await Assert.ThrowsAsync<ForbiddenException>(() => RunAsync(mail => mail.TryAsync(editor)));
        await Assert.ThrowsAsync<ForbiddenException>(() => RunAsync(mail => mail.DisconnectAsync(editor)));
    }

    /// <summary>Somebody whose password is new gets a mail.</summary>
    private async Task<Person> ChangedPasswordAsync()
    {
        var person = await app.AddPersonAsync("Reader" + Guid.NewGuid().ToString("N")[..6]);
        await app.WithAsync(async sp =>
        {
            var sessions = sp.GetRequiredService<SessionService>();
            var session = await sessions.FindAsync(await sp.GetRequiredService<SignInService>().SignInAsync(person.Email, TestApp.Password, false, new ClientInfo(null, null)));
            await sp.GetRequiredService<AccountService>().ChangePasswordAsync(session!, TestApp.Password, "quite another one 7");
        });
        return person;
    }

    private Task<List<Job>> JobsAsync() => app.WithDbAsync(db => db.Jobs.AsNoTracking().ToListAsync());

    private Task<MailView> ViewAsync() => app.WithAsync(sp => sp.GetRequiredService<MailConnection>().GetAsync(_admin));

    private Task RunAsync(Func<MailConnection, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<MailConnection>()));
}
