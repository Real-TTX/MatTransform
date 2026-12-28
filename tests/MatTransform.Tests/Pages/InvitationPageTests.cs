using System.Net;
using MatTransform.Core;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

/// <summary>How a second person comes in: with a link in a mail, or with one that is handed over.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class InvitationPageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Without_a_mail_server_the_link_is_copied_and_with_one_it_is_mailed()
    {
        var person = await app.AddPersonAsync("Admin", AppRole.Administrator);
        using var admin = await app.BrowserAsync(person);
        var made = await InviteAsync(admin, "Berta Beispiel", "berta@example.com");
        var path = LinkIn(made, "http://localhost/invitation/");
        Assert.Contains("Schick Berta Beispiel diesen Link.", made.Text, StringComparison.Ordinal);
        var people = await admin.GetAsync("/settings/people");
        Assert.Contains("berta@example.com", people.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("/invitation/", people.Html, StringComparison.Ordinal); // it stands there once
        Assert.Empty(app.Mail.To("berta@example.com"));

        using var berta = app.Browser();
        var form = await berta.GetAsync(path);
        Assert.Contains("value=\"berta@example.com\" autocomplete=\"username\" readonly", form.Html, StringComparison.Ordinal);
        Assert.Equal("/", (await berta.FillAsync(path, ("Password", TestApp.Password))).Location);
        Assert.Contains("Berta Beispiel", (await berta.GetAsync("/")).Text, StringComparison.Ordinal);
        Assert.Equal(AppRole.Checker, await RoleAsync("berta@example.com"));

        await app.ConnectMailAsync();
        admin.Host = "falkner.example"; // what the request claims never gets into a mail
        Assert.Equal("/settings/people", (await InviteAsync(admin, "Carl Beispiel", "carl@example.com", "Editor")).Location);
        people = await admin.GetAsync("/settings/people");
        Assert.DoesNotContain("/invitation/", people.Html, StringComparison.Ordinal);
        Assert.Contains("data-toast=\"Die Einladung an carl@example.com ist unterwegs.\"", people.Html, StringComparison.Ordinal);

        await app.WorkAsync();
        using var carl = app.Browser();
        path = FakeMail.PathIn(Assert.Single(app.Mail.To("carl@example.com")), TestApp.PublicUrl);
        Assert.Equal("/", (await carl.FillAsync(path, ("Name", "Carl Neumann"), ("Password", TestApp.Password))).Location);
        Assert.Equal(AppRole.Editor, await RoleAsync("carl@example.com"));

        // used up
        using var late = app.Browser();
        var old = await late.GetAsync(path);
        Assert.Contains("Diese Einladung gilt nicht mehr.", old.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Password\"", old.Html, StringComparison.Ordinal);

        // the other tests have neither
        await app.WithAsync(sp => sp.GetRequiredService<MailConnection>().DisconnectAsync(person));
        await app.WithAsync(sp => sp.GetRequiredService<SettingService>().SaveAddressAsync(person, null));
    }

    [DbFact]
    public async Task An_invitation_is_sent_again_or_withdrawn()
    {
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Again", AppRole.Administrator));
        var first = LinkIn(await InviteAsync(admin, "Dora Beispiel", "dora@example.com", "Viewer"), "http://localhost/invitation/");
        var id = await app.WithDbAsync(db => db.Invitations.Where(x => x.EmailKey == EmailAddress.Normalize("dora@example.com")).Select(x => x.Id).SingleAsync());

        var form = await admin.GetAsync("/settings/people/invite?again=" + id);
        Assert.Contains("value=\"Dora Beispiel\"", form.Html, StringComparison.Ordinal);
        var second = LinkIn(await admin.FillAsync("/settings/people/invite?again=" + id, ("Name", "Dora Beispiel")), "http://localhost/invitation/");
        using var dora = app.Browser();
        Assert.Contains("gilt nicht mehr", (await dora.GetAsync(first)).Text, StringComparison.Ordinal);
        Assert.Contains("Leg dein Konto an.", (await dora.GetAsync(second)).Text, StringComparison.Ordinal);

        id = await app.WithDbAsync(db => db.Invitations.Where(x => x.EmailKey == EmailAddress.Normalize("dora@example.com")).Select(x => x.Id).SingleAsync());
        Assert.Equal("/settings/people", (await admin.PostAsync("/settings/people?handler=Withdraw", await admin.TokenAsync("/settings/people"), ("id", id.ToString()))).Location);
        Assert.Contains("gilt nicht mehr", (await dora.GetAsync(second)).Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/settings/people/invite?again=" + id)).Status);
    }

    [DbFact]
    public async Task Mistakes_stand_at_their_field_and_what_was_typed_stays()
    {
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Mistakes", AppRole.Administrator));
        var answer = await InviteAsync(admin, "Emil Beispiel", "not an address", "Editor");
        Assert.Contains("Gib eine gültige E-Mail-Adresse ein.", answer.Text, StringComparison.Ordinal);
        Assert.Contains("value=\"Emil Beispiel\"", answer.Html, StringComparison.Ordinal);
        Assert.Matches("value=\"Editor\"[^>]* checked", answer.Html);

        var path = LinkIn(await InviteAsync(admin, "Emil Beispiel", "emil@example.com"), "http://localhost/invitation/");
        using var emil = app.Browser();
        Assert.Contains("Mindestens 10 Zeichen.", (await emil.FillAsync(path, ("Password", "short"))).Text, StringComparison.Ordinal);
    }

    private static Task<Answer> InviteAsync(Browser admin, string name, string email, string role = "Checker") =>
        admin.FillAsync("/settings/people/invite", ("Name", name), ("Email", email), ("Role", role));

    /// <summary>The path of the link that is there to be copied.</summary>
    internal static string LinkIn(Answer page, string begin)
    {
        var start = page.Html.IndexOf(begin, StringComparison.Ordinal);
        Assert.True(start >= 0, $"There is no link that begins with {begin}.");
        return new Uri(page.Html[start..page.Html.IndexOf('<', start)]).PathAndQuery;
    }

    private Task<AppRole> RoleAsync(string email) => app.WithDbAsync(db => db.Accounts.Where(x => x.EmailKey == EmailAddress.Normalize(email)).Select(x => x.Role).SingleAsync());
}
