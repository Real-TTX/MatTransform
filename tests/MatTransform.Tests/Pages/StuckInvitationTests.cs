using System.Text.RegularExpressions;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

[Collection(DatabaseCollection.Name)]
public sealed partial class StuckInvitationTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task When_the_mail_does_not_get_out_the_list_says_so_and_offers_a_link()
    {
        using var admin = await app.BrowserAsync(await app.AddPersonAsync("Stuck", AppRole.Administrator));
        await app.ConnectMailAsync();
        await admin.FillAsync("/settings/people/invite", ("Name", "Frieda Beispiel"), ("Email", "frieda@example.com"), ("Role", "Checker"));
        await admin.FillAsync("/settings/people/invite", ("Name", "Gustav Beispiel"), ("Email", "gustav@example.com"), ("Role", "Checker"));
        Assert.DoesNotContain("Mail wartet", (await admin.GetAsync("/settings/people")).Text, StringComparison.Ordinal); // it is about to go
        app.Mail.Trouble = MailTrouble.Server;
        await app.WorkAsync();
        Assert.Contains("frieda@example.com Prüfer Mail wartet Link erstellen", Marked(await admin.GetAsync("/settings/people?q=frieda")), StringComparison.Ordinal);
        Assert.Contains("2 Mails gehen nicht raus. Der Mailserver antwortet nicht.", (await admin.GetAsync("/settings/connections/mail")).Text, StringComparison.Ordinal);

        var frieda = await app.WithDbAsync(db => db.Invitations.Where(x => x.Name == "Frieda Beispiel").Select(x => x.Id).SingleAsync());
        var made = await admin.PostAsync("/settings/people?handler=Link", await admin.TokenAsync("/settings/people"), ("id", frieda.ToString()));
        Assert.Contains("Schick Frieda Beispiel diesen Link.", made.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Mail wartet", Marked(await admin.GetAsync("/settings/people?q=frieda")), StringComparison.Ordinal);

        Assert.Contains("Eine Mail wartet noch und geht dann nicht mehr raus.", (await admin.GetAsync("/settings/connections/mail")).Html, StringComparison.Ordinal);
        await admin.PostAsync("/settings/connections/mail?handler=Disconnect", await admin.TokenAsync("/account"));
        Assert.Contains("Mail ging nicht raus Link erstellen", Marked(await admin.GetAsync("/settings/people?q=gustav")), StringComparison.Ordinal);
        app.Mail.Trouble = null;
        await app.WorkAsync();
        Assert.Empty(app.Mail.To("frieda@example.com"));

        using var guest = app.Browser();
        Assert.Equal("/", (await guest.FillAsync(InvitationPageTests.LinkIn(made, TestApp.PublicUrl + "/invitation/"), ("Password", TestApp.Password))).Location);

        // the text, and at a button without one what it says when it is pointed at
        static string Marked(Answer page) => Browser.Plain(Tip().Replace(page.Html, "> $1 <"));
    }

    [GeneratedRegex("data-tip=\"([^\"]+)\"[^>]*>")]
    private static partial Regex Tip();
}
