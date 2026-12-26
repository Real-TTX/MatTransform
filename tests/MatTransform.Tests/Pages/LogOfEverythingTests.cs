using System.Net;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>Does everything once that people can do, the way they do it, and then reads the log.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class LogOfEverythingTests(TestApp app) : IClassFixture<TestApp>
{
    private const string New = "quite another one 7";

    [DbFact]
    public async Task Everything_somebody_does_stands_in_the_log()
    {
        using var ada = app.Browser();
        await ada.FillAsync("/register", ("Name", "Ada"), ("Email", "ada@example.com"), ("Password", TestApp.Password));
        await ada.FillAsync("/account/email", ("Email", "ada@example.org"), ("Password", TestApp.Password));
        await ada.FillAsync("/settings/system", ("Address", TestApp.PublicUrl));
        await ada.FillAsync("/settings/connections/mail", ("Host", "smtp.example.com"), ("Port", "587"), ("From", "prices@example.com"));

        await ada.FillAsync("/settings/people/invite", ("Name", "Nobody"), ("Email", "nobody@example.com"), ("Role", "Viewer"));
        var invitation = await app.WithDbAsync(db => db.Invitations.Select(x => x.Id.ToString()).SingleAsync());
        await HandleAsync(ada, "/settings/people", "Link", ("id", invitation));
        await HandleAsync(ada, "/settings/people", "Withdraw", ("id", invitation));
        await ada.FillAsync("/settings/people/invite", ("Name", "Berta"), ("Email", "berta@example.com"), ("Role", "Viewer"));
        await app.WorkAsync();
        using var berta = app.Browser();
        await berta.FillAsync(FakeMail.PathIn(app.Mail.To("berta@example.com")[^1], TestApp.PublicUrl), ("Password", TestApp.Password));
        await berta.FillAsync("/account/password", ("Old", TestApp.Password), ("Password", New));

        await SecondFactor.TurnOnAsync(app, berta);
        var codes = SecondFactor.CodesOn(await HandleAsync(berta, SecondFactor.Page, "NewCodes"));
        using var second = app.Browser();
        await second.FillAsync("/login", ("Email", "berta@example.com"), ("Password", New));
        await second.FillAsync("/login/code?recovery=true", ("Code", codes[0]));
        await HandleAsync(second, SecondFactor.Page, "TurnOff");
        await SecondFactor.TurnOnAsync(app, second);

        // wrong again and again
        using var stranger = app.Browser();
        await stranger.FillAsync("/login", ("Email", "berta@example.com"), ("Password", New));
        for (var i = 0; i < 10; i++)
        {
            await stranger.FillAsync("/login/code", ("Code", "000000"));
            await stranger.FillAsync("/login", ("Email", "ada@example.org"), ("Password", "wrong"));
        }

        var page = "/settings/people/" + await app.WithDbAsync(db => db.Accounts.Where(x => x.Name == "Berta").Select(x => x.Id).SingleAsync());
        await HandleAsync(ada, page, "TurnOffTwoFactor");
        await HandleAsync(ada, page, "NewPassword");
        await ada.FillAsync(page, ("Name", "Berta Neu"), ("Role", "Editor"), ("Disabled", "true"));
        await ada.FillAsync(page, ("Disabled", "false"));
        await stranger.FillAsync("/forgot", ("Email", "berta@example.com"));
        await app.WorkAsync();
        await stranger.FillAsync(FakeMail.PathIn(app.Mail.To("berta@example.com")[^1], TestApp.PublicUrl), ("Password", TestApp.Password));
        app.Mail.Trouble = MailTrouble.Recipient;
        await app.WorkAsync();
        await HandleAsync(ada, page, "Delete");
        await HandleAsync(ada, "/settings/connections/mail", "Disconnect");

        Assert.Empty(Enum.GetValues<LogAction>().Except((await app.LogAsync()).Select(line => line.Action)));
    }

    private static async Task<Answer> HandleAsync(Browser browser, string page, string handler, params (string Name, string Value)[] fields)
    {
        var answer = await browser.PostAsync($"{page}?handler={handler}", [await browser.TokenAsync(page), .. fields]);
        Assert.True(answer.Status is HttpStatusCode.OK or HttpStatusCode.Redirect, $"{page} {handler}: {answer.Status}");
        return answer;
    }
}
