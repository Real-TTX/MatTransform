using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Files;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        Assert.Equal(0, await PasswordLink.WriteAsync(app.Scopes, "ada@example.org", TextWriter.Null));
        app.Mail.Trouble = MailTrouble.Recipient;
        await app.WorkAsync();
        await HandleAsync(ada, page, "Delete");
        await HandleAsync(ada, "/settings/connections/mail", "Disconnect");

        await TargetsAndRulesAsync(ada);
        await DeliveriesAsync(ada);
        await ResultsAsync(ada);
        await BackupsAsync(ada);

        Assert.Empty(Enum.GetValues<LogAction>().Except((await app.LogAsync()).Select(line => line.Action)));
    }

    private static async Task TargetsAndRulesAsync(Browser ada)
    {
        var target = (await ada.FillAsync("/targets/new", ("Name", "Newsletter"), ("TechnicalName", "newsletter"))).Location!;
        await ada.FillAsync(target + "/details", ("Description", "Jeden Montag"));
        await ada.FillAsync(target + "/fields/new", ("Name", "Titel"), ("TechnicalName", "title"));
        await ada.FillAsync(target + "/fields/new", ("Name", "Preis"), ("TechnicalName", "price"), ("Type", "Money"), ("Group", "Article"));
        var fields = await ada.GetAsync(target);
        var (title, price) = (fields.Values("Keys")[0], fields.Values("Keys")[1]);
        await ada.FillAsync($"{target}/fields/{title}", ("Description", "Steht oben"));
        await ada.SendAsync(await ada.GetAsync(target), ("Keys", price), ("Keys", title));

        await ada.FillAsync(target + "/words/new", ("Column", "Artikel"), ("Field", title));
        await ada.FillAsync(target + "/words/new", ("Column", "VK"), ("Field", price));
        var words = await ada.GetAsync(target + "/words");
        var keys = words.Values("Keys");
        await ada.SendAsync(words, [.. keys.Reverse().Select(key => ("Keys", key))]);
        var word = $"{target}/words/{keys.First(key => key != "samename")}";
        await ada.FillAsync(word, ("Column", "Artikelname"));
        await PressAsync(ada, word, "Delete");

        foreach (var name in new[] { "Montag", "Dienstag" })
        {
            await ada.FillAsync(target + "/outputs/new", ("Name", name), ("Fields", title));
        }

        var outputs = await ada.GetAsync(target + "/outputs");
        await ada.SendAsync(outputs, [.. outputs.Values("Keys").Reverse().Select(key => ("Keys", key))]);
        var output = Regex.Match(outputs.Html, $"{target}/outputs/[0-9]+").Value;
        await ada.FillAsync(output, ("Description", "Zum Wochenanfang"));
        await PressAsync(ada, output, "Delete");
        await PressAsync(ada, $"{target}/fields/{price}", "Delete");
        await PressAsync(ada, target + "/details", "Delete");

        await ada.FillAsync("/rules/new", ("Name", "Preise"), ("Document", """{"steps":[{"step":"tidySpaces"}]}"""));
        var rule = Regex.Matches((await ada.GetAsync("/rules")).Html, "/rules/[0-9]+")[^1].Value;
        await ada.FillAsync(rule, ("Name", "Preise lesen"));
        await PressAsync(ada, rule, "Delete");
    }

    private async Task DeliveriesAsync(Browser ada)
    {
        var list = (await ada.UploadAsync("/", ("Falkner.csv", Lists.Csv()))).Location!;
        var broken = (await ada.UploadAsync("/import", ("Pellin.pdf", "%PDF-1.4"u8.ToArray()))).Location!.Split('?')[0];
        await app.WorkAsync("files");
        await ada.FillAsync((await ada.GetAsync(list)).Location!, ("Name", "Falkner"));
        await HandleAsync(ada, broken, "Delete");
        await HandleAsync(ada, "/deliveries/" + await app.FailAsync(await app.WithDbAsync(db => db.Accounts.Where(x => x.Name == "Ada").Select(x => new Person(x.Id, x.Name, x.Email, x.Language, x.Theme, x.Role)).SingleAsync()), "Tannhof.csv"), "Retry");
    }

    private async Task ResultsAsync(Browser ada)
    {
        var person = await app.WithDbAsync(db => db.Accounts.Where(x => x.Name == "Ada").Select(x => new Person(x.Id, x.Name, x.Email, x.Language, x.Theme, x.Role)).SingleAsync());
        var bench = "/workbench/" + await app.BeginAsync(person, await app.TargetAsync(new CsvFormat()), "Lindvogel") + "/output";
        await app.OutputAsync(person, await app.WithDbAsync(db => db.Drafts.Where(x => x.Name == "Lindvogel").Select(x => x.Id).SingleAsync()));
        var saved = await ada.SendAsync(await ada.GetAsync(bench), ("putOut", "false"));
        await app.WorkAsync("files");
        var list = (await ada.UploadAsync("/import", ("Lindvogel neu.csv", Encoding.UTF8.GetBytes(PutOut.List)))).Location!.Split('?')[0];
        await app.WorkAsync("files");
        var profile = await app.WithDbAsync(db => db.Profiles.Select(x => x.Id.ToString()).SingleAsync());
        await PressAsync(ada, "/profiles/" + profile, "Copy");
        var copy = await app.WithDbAsync(db => db.Profiles.Where(x => x.Id.ToString() != profile).Select(x => x.Id.ToString()).SingleAsync());
        await ChooseAsync(ada, list, copy);
        await ChooseAsync(ada, list, profile);
        var result = await ada.GetAsync(saved.Location!);
        await HandleAsync(ada, saved.Location!, "PutOut", ("Run", result.Values("Run")[0]), ("Outputs", result.Values("Outputs")[0]));
        await app.WorkAsync("files");
        var id = long.Parse(list.Split('/')[^1], CultureInfo.InvariantCulture);
        await app.WithDbAsync(db => db.Deliveries.Where(x => x.Id == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.State, DeliveryState.Failed)));
        await HandleAsync(ada, list, "Retry");
        await app.WithDbAsync(db => db.Jobs.ExecuteUpdateAsync(set => set.SetProperty(x => x.Lost, 2))); // the program has died twice over it
        await app.WorkAsync("files");
        await ChooseAsync(ada, list, copy);
        await PressAsync(ada, "/profiles/" + copy, "Delete");
        await ChooseAsync(ada, list, profile);
        await KnownAsync(ada, list, id);
    }

    private async Task BackupsAsync(Browser ada)
    {
        const string Here = "/settings/backup";
        var person = await app.WithDbAsync(db => db.Accounts.Where(x => x.Name == "Ada").Select(x => new Person(x.Id, x.Name, x.Email, x.Language, x.Theme, x.Role)).SingleAsync());
        var saved = await app.PutOutAsync(person, await app.TargetAsync(new CsvFormat()), "Pellin");
        await app.SaveAsync(person, await app.ReopenAsync(person, saved.Delivery!.Value)); // a second version
        await app.WorkAsync("files");
        await ada.GetAsync($"/profiles/{saved.Profile}/file");
        await HandleAsync(ada, Here, "Make");
        var backup = app.BackupFiles()[0].Name;
        await ada.FillAsync(Here, ("Keep", "10"));
        await NumberAsync(2, int.MaxValue); // after it there is no next one
        await HandleAsync(ada, Here, "Make");
        await NumberAsync(int.MaxValue, 2);
        var most = (await app.BytesAsync(backup)).Length - 1; // one version fewer has room
        await app.WithAsync(async sp =>
        {
            var store = sp.GetRequiredService<BackupStore>();
            (var before, store.Most) = (store.Most, most);
            await HandleAsync(ada, Here, "Make");
            store.Most = before;
        });
        await ada.SendAsync(await ada.GetAsync($"{Here}/restore?name={backup}"));
        await HandleAsync(ada, Here, "Delete", ("name", backup));
        await app.CopyAsync(saved.Delivery.Value, 12);
        await app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.KeepDeliveries, 10)));
        await app.CareAsync();
        await app.WithAsync(async sp =>
        {
            var store = sp.GetRequiredService<FileStore>();
            var free = store.Free;
            store.Free = () => 0;
            await HandleAsync(ada, Here, "Make");
            store.Free = free;
        });

        Task NumberAsync(int from, int to) => app.WithDbAsync(db => db.Versions.Where(x => x.ProfileId == saved.Profile && x.Number == from).ExecuteUpdateAsync(set => set.SetProperty(x => x.Number, to)));
    }

    private async Task ChooseAsync(Browser ada, string list, string profile)
    {
        await ada.FillAsync(list.Replace("/deliveries", "/import", StringComparison.Ordinal), ("Profile", profile));
        await app.WorkAsync("files");
    }

    /// <summary>The next lists of a supplier, and what becomes of the profile.</summary>
    private async Task KnownAsync(Browser ada, string before, long id)
    {
        var profile = "/profiles/" + await app.WithDbAsync(db => db.Profiles.Select(x => x.Id).SingleAsync());
        var again = await ada.GetAsync(before);
        await HandleAsync(ada, before, "PutOut", ("Run", again.Values("Run")[0]), ("Outputs", again.Values("Outputs")[0]));
        await app.WorkAsync("files");
        await ada.FillAsync(profile + "/details", ("Description", "Kommt jeden Monat"));
        var version = await app.WithDbAsync(db => db.Profiles.Select(x => x.CurrentVersionId!.Value).SingleAsync());
        await app.WithDbAsync(db => db.Runs.Where(x => x.VersionId == version).ExecuteUpdateAsync(set => set.SetProperty(x => x.AppVersion, "0.0.1")));
        await HandleAsync(ada, before, "Calculate", ("Run", await app.WithDbAsync(db => db.Deliveries.Where(x => x.Id == id).Select(x => x.RunId.ToString()!).SingleAsync())));
        await app.WorkAsync("files");
        await HandleAsync(ada, before, "Keep");
        var asked = (await ada.UploadAsync("/import", ("Lindvogel dritte.csv", Encoding.UTF8.GetBytes(PutOut.List.Replace("price", "amount", StringComparison.Ordinal))))).Location!.Split('?')[0];
        await app.WorkAsync("files");
        await ada.SendAsync(await ada.GetAsync(asked + "/question"), ("Answers[0].Choice", "Other"), ("Answers[0].Other", "amount"));
        await app.WorkAsync("files");
        await PressAsync(ada, profile, "Delete");
    }

    /// <summary>Another button of the form on this page.</summary>
    private static async Task PressAsync(Browser browser, string page, string handler)
    {
        var answer = await browser.SendToAsync($"{page}?handler={handler}", await browser.GetAsync(page));
        Assert.True(answer.Status == HttpStatusCode.Redirect, $"{page} {handler}: {answer.Status} {answer.Text}");
    }

    private static async Task<Answer> HandleAsync(Browser browser, string page, string handler, params (string Name, string Value)[] fields)
    {
        var answer = await browser.PostAsync($"{page}?handler={handler}", [await browser.TokenAsync(page), .. fields]);
        Assert.True(answer.Status is HttpStatusCode.OK or HttpStatusCode.Redirect, $"{page} {handler}: {answer.Status}");
        return answer;
    }
}
