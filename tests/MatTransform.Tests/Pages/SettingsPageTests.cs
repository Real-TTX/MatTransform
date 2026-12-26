using System.Net;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Tests.Services.Mail;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Tests.Pages;

[Collection(DatabaseCollection.Name)]
public sealed class SettingsPageTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Mail = "/settings/connections/mail";

    [DbFact]
    public async Task The_mail_server_is_connected_checked_and_disconnected()
    {
        var person = await app.AddPersonAsync("Mailer", AppRole.Administrator);
        using var admin = await app.BrowserAsync(person);
        await admin.FillAsync("/settings/system", ("Address", ""));
        Assert.Contains("Mail Für Einladungen und neue Passwörter Aus", (await admin.GetAsync("/settings/connections")).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Trennen", (await admin.GetAsync(Mail)).Text, StringComparison.Ordinal);

        (string, string)[] fields = [("Host", "smtp.example.com"), ("Port", "587"), ("UserName", "post"), ("Password", "secret of the post"), ("From", "prices@example.com")];
        app.Mail.Trouble = MailTrouble.SignIn;
        var refused = await admin.FillAsync(Mail, fields);
        Assert.Contains("value=\"smtp.example.com\"", refused.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("secret of the post", refused.Html, StringComparison.Ordinal);
        Assert.Contains("Mail Für Einladungen und neue Passwörter Aus", (await admin.GetAsync("/settings/connections")).Text, StringComparison.Ordinal);
        app.Mail.Trouble = null;
        Assert.Equal("/settings/connections", (await admin.FillAsync(Mail, fields)).Location);
        var page = await admin.GetAsync("/settings/connections");
        Assert.Contains($"data-toast=\"Mail ist verbunden. Eine Probe ging an {person.Email}.\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("Mail smtp.example.com Verbunden", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Trag die Adresse von MatTransform ein.", page.Text, StringComparison.Ordinal); // it went along with the server
        Assert.Contains("value=\"http://localhost\"", (await admin.GetAsync("/settings/system")).Html, StringComparison.Ordinal);
        page = await admin.GetAsync(Mail);
        Assert.DoesNotContain("name=\"Address\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("secret of the post", page.Html, StringComparison.Ordinal);
        await admin.FillAsync("/settings/system", ("Address", ""));
        Assert.Contains("Trag die Adresse von MatTransform ein.", (await admin.GetAsync("/settings/connections")).Text, StringComparison.Ordinal);

        app.Mail.Trouble = MailTrouble.Recipient;
        page = await admin.FillAsync(Mail, fields);
        Assert.Contains($"Der Mailserver nimmt {person.Email} nicht an. Ändere zuerst deine E-Mail-Adresse. E-Mail ändern", page.Text, StringComparison.Ordinal);
        app.Mail.Trouble = null;

        Assert.Contains("Gib eine Zahl von 1 bis 65535 ein.", (await admin.FillAsync(Mail, ("Port", "many"))).Text, StringComparison.Ordinal);
        Assert.Equal("/settings/connections", (await admin.PostAsync(Mail + "?handler=Disconnect", await admin.TokenAsync(Mail))).Location);
        Assert.Contains("Mail Für Einladungen und neue Passwörter Aus", (await admin.GetAsync("/settings/connections")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_address_for_links_is_saved_as_it_has_to_be()
    {
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("System", AppRole.Administrator));
        var page = await admin.GetAsync("/settings/system");
        Assert.Contains("PostgreSQL 17", page.Text, StringComparison.Ordinal);
        Assert.Contains("value=\"http://localhost\"", page.Html, StringComparison.Ordinal); // the one in use needs only a look
        Assert.Contains("Noch nicht gespeichert.", page.Text, StringComparison.Ordinal);
        Assert.Contains(AppVersion.Current, page.Text, StringComparison.Ordinal);
        Assert.Contains("Gib eine Adresse wie", (await admin.FillAsync("/settings/system", ("Address", "prices"))).Text, StringComparison.Ordinal);
        Assert.Equal("/settings/system", (await admin.FillAsync("/settings/system", ("Address", " https://Prices.example.com/ "))).Location);
        Assert.Contains("value=\"https://prices.example.com\"", (await admin.GetAsync("/settings/system")).Html, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task The_log_is_filtered_and_downloaded_in_the_language_of_whoever_looks()
    {
        var person = await app.AddPersonAsync("Reader", AppRole.Administrator);
        var other = await app.AddPersonAsync("Blocked");
        using var admin = await app.BrowserAsync(person);
        await admin.FillAsync("/settings/people/" + other.Id, ("Disabled", "true"));
        var all = await admin.GetAsync("/settings/log");
        Assert.Contains("Heute, ", all.Text, StringComparison.Ordinal);
        Assert.Contains("· Reader (Reader@example.com)", all.Text, StringComparison.Ordinal);
        Assert.Contains("Blocked", (await admin.GetAsync("/settings/log?show=People")).Text, StringComparison.Ordinal);
        Assert.Contains("Hier ist nichts.", (await admin.GetAsync("/settings/log?show=Problems")).Text, StringComparison.Ordinal);

        var file = await admin.GetAsync("/settings/log/file?show=People");
        Assert.Equal(HttpStatusCode.OK, file.Status);
        Assert.Contains("Reader", file.Html, StringComparison.Ordinal);
        Assert.Equal("protokoll.csv", file.File);
        await admin.PostAsync("/account?handler=", await admin.TokenAsync("/account"), ("Name", "Reader"), ("Language", Languages.English));
        Assert.Equal("log.csv", (await admin.GetAsync("/settings/log/file")).File);
    }
}

/// <summary>What the installation fixes can be seen and tried, but not changed.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class FixedSettingsPageTests(FixedApp app) : IClassFixture<FixedApp>
{
    [DbFact]
    public async Task There_is_no_form_for_what_is_fixed()
    {
        var person = await app.AddPersonAsync("Fixed", AppRole.Administrator);
        using var admin = await app.BrowserAsync(person);
        var mail = await admin.GetAsync("/settings/connections/mail");
        Assert.Contains("relay.example.com", mail.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Host\"", mail.Html, StringComparison.Ordinal);
        var system = await admin.GetAsync("/settings/system");
        Assert.Contains(TestApp.PublicUrl, system.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Address\"", system.Html, StringComparison.Ordinal);

        Assert.Equal("/settings/connections", (await admin.PressAsync("/settings/connections/mail", "Prüfen")).Location);
        Assert.Single(app.Mail.To(person.Email));
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync("/settings/connections/mail?handler=Save", await admin.TokenAsync("/account"), ("Host", "smtp.example.com"), ("Port", "25"), ("From", "a@example.com"))).Status);
        app.Mail.Trouble = MailTrouble.Open;
        Assert.Equal(HttpStatusCode.OK, (await admin.PressAsync("/settings/connections/mail", "Prüfen")).Status);
    }
}
