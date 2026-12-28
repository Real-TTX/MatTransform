using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using MatTransform.Core.Rights;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Structure;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>Which page opens for whom. A page that is not in the table fails here.</summary>
[Collection(DatabaseCollection.Name)]
public sealed partial class AccessTests(SampleApp app) : IClassFixture<SampleApp>
{
    private const string Nobody = "nobody";
    private const int Ok = 200;
    private const int Away = 302;
    private const int No = 403;

    /// <summary>A delivery that has gone out, and one of its files.</summary>
    private (long Delivery, long File, long Profile) _written = (1, 1, 1);

    /// <summary>What opening an address answers: signed out, then in the order of <see cref="AppRole"/>.</summary>
    private static readonly Dictionary<string, int[]> Table = new(StringComparer.Ordinal)
    {
        ["/"] = [Away, Ok, Ok, Ok, Ok],
        ["/about"] = [Away, Ok, Ok, Ok, Ok],
        ["/account"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/email"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/password"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/sessions"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/two-factor"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/theme"] = [Away, Away, Away, Away, Away],
        ["/deliveries"] = [Away, Ok, Ok, Ok, Ok],
        ["/deliveries/{id:long}"] = [Away, Ok, Ok, Ok, Ok],
        ["/deliveries/{id:long}/question"] = [Away, No, Away, Away, Away], // nothing is asked about it
        ["/deliveries/{id:long}/files"] = [Away, Ok, Ok, Ok, Ok],
        ["/deliveries/{id:long}/files/{file:long}"] = [Away, Ok, Ok, Ok, Ok],
        ["/deliveries/{id:long}/result"] = [Away, Ok, Ok, Ok, Ok],
        ["/deliveries/{id:long}/rows"] = [Away, Ok, Ok, Ok, Ok],
        ["/deliveries/{id:long}/original"] = [Away, Ok, Ok, Ok, Ok],
        ["/error"] = [404, 404, 404, 404, 404], // there is nothing to see when nothing went wrong
        ["/forgot"] = [Ok, Ok, Ok, Ok, Ok],
        ["/import"] = [Away, No, Ok, Ok, Ok],
        ["/import/{id:long}"] = [Away, No, Ok, Ok, Ok],
        ["/invitation/{token}"] = [Ok, Ok, Ok, Ok, Ok],
        ["/language"] = [Away, Away, Away, Away, Away],
        ["/login"] = [Ok, Away, Away, Away, Away],
        ["/login/code"] = [Away, Away, Away, Away, Away], // only between the password and the code
        ["/logout"] = [Away, Away, Away, Away, Away],
        ["/profiles"] = [Away, Ok, Ok, Ok, Ok],
        ["/profiles/file"] = [Away, No, No, No, Ok],
        ["/profiles/{id:long}"] = [Away, Ok, Ok, Ok, Ok],
        ["/profiles/{id:long}/details"] = [Away, No, No, Ok, Ok],
        ["/profiles/{id:long}/file"] = [Away, No, No, Ok, Ok],
        ["/profiles/{id:long}/versions"] = [Away, Ok, Ok, Ok, Ok],
        ["/profiles/{id:long}/versions/{number:int}"] = [Away, Ok, Ok, Ok, Ok],
        ["/register"] = [Away, Away, Away, Away, Away],
        ["/reset"] = [Ok, Ok, Ok, Ok, Ok],
        ["/rules"] = [Away, Ok, Ok, Ok, Ok],
        ["/rules/{rule}"] = [Away, No, No, Ok, Ok],
        ["/settings"] = [Away, No, No, No, Away],
        ["/settings/backup"] = [Away, No, No, No, Ok],
        ["/settings/backup/file/{name}"] = [Away, No, No, No, 404], // there is no backup yet
        ["/settings/backup/restore"] = [Away, No, No, No, Away], // nothing is chosen
        ["/settings/connections"] = [Away, No, No, No, Ok],
        ["/settings/connections/mail"] = [Away, No, No, No, Ok],
        ["/settings/log"] = [Away, No, No, No, Ok],
        ["/settings/log/file"] = [Away, No, No, No, Ok],
        ["/settings/people"] = [Away, No, No, No, Ok],
        ["/settings/people/{id:long}"] = [Away, No, No, No, Ok],
        ["/settings/people/invite"] = [Away, No, No, No, Ok],
        ["/settings/system"] = [Away, No, No, No, Ok],
        ["/targets"] = [Away, Ok, Ok, Ok, Ok],
        ["/targets/new"] = [Away, No, No, Ok, Ok],
        ["/targets/{id:long}"] = [Away, Ok, Ok, Ok, Ok],
        ["/targets/{id:long}/details"] = [Away, No, No, Ok, Ok],
        ["/targets/{id:long}/fields/{field}"] = [Away, No, No, Ok, Ok],
        ["/targets/{id:long}/outputs"] = [Away, Ok, Ok, Ok, Ok],
        ["/targets/{id:long}/outputs/{output}"] = [Away, No, No, Ok, Ok],
        ["/targets/{id:long}/words"] = [Away, Ok, Ok, Ok, Ok],
        ["/targets/{id:long}/words/{word}"] = [Away, No, No, Ok, Ok],
        ["/workbench/{draft:long}/compare"] = [Away, No, No, 404, 404], // the first draft is one for a new supplier
        ["/workbench/{draft:long}/{station=fields}/{field?}"] = [Away, No, No, Ok, Ok],
    };

    [Fact]
    public void Every_page_stands_in_the_table() => Assert.Equal(Built.Pages.Select(page => page.Address).Order(StringComparer.Ordinal), Table.Keys.Order(StringComparer.Ordinal));

    [DbFact]
    public async Task Every_page_opens_only_for_the_roles_in_the_table()
    {
        var browsers = await EverybodyAsync();
        var someone = await app.AddPersonAsync("Someone");
        var sender = await app.AddPersonAsync("Sender", AppRole.Editor);
        await app.ReadAsync(sender, "Falkner.csv", Lists.Csv()); // the first delivery, number 1
        await app.BeginAsync(sender, "Tannhof.csv", Lists.Csv()); // and the first draft
        var saved = await app.PutOutAsync(sender, await app.TargetAsync(new CsvFormat()), "Pellin");
        _written = (saved.Delivery!.Value, (await app.ResultAsync(sender, saved.Delivery.Value)).Files[0].Id, saved.Profile);
        var wrong = new List<string>();
        foreach (var (address, expected) in Table)
        {
            foreach (var ((who, browser), status) in browsers.Zip(expected))
            {
                var answer = await browser.GetAsync(Real(address, someone.Id));
                if ((int)answer.Status != status)
                {
                    wrong.Add($"{address} for {who}: {(int)answer.Status} instead of {status}");
                }
            }
        }

        Repository.Clean(wrong);
    }

    [DbFact]
    public async Task Between_the_password_and_the_code_only_what_is_open_to_everybody_opens()
    {
        var person = await app.AddPersonAsync("Half", AppRole.Administrator);
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.TwoFactorAt, DateTime.UtcNow)));
        using var browser = await app.BrowserAsync(person);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/login/code")).Status);
        var wrong = new List<string>();
        foreach (var page in Built.Pages.Where(page => !page.Model.IsDefined(typeof(OpenToAllAttribute), true) && page.Address != "/login/code"))
        {
            var answer = await browser.GetAsync(Real(page.Address, person.Id));
            if (answer.Location?.StartsWith("/login/code", StringComparison.Ordinal) != true)
            {
                wrong.Add($"{page.Address}: {answer.Status} {answer.Location}");
            }
        }

        Repository.Clean(wrong);
    }

    [DbFact]
    public async Task Nothing_can_be_sent_without_the_token_of_the_form()
    {
        var browsers = await EverybodyAsync();
        var open = Built.Pages.Where(page => page.Model.IsDefined(typeof(OpenToAllAttribute), true)).Select(page => page.Address).ToHashSet(StringComparer.Ordinal);
        var wrong = new List<string>();
        foreach (var (address, expected) in Table.Where(line => line.Key != "/error"))
        {
            foreach (var ((who, browser), status) in browsers.Zip(expected))
            {
                var answer = await browser.PostAsync(Real(address, 1), ("Email", "a@example.com"));
                var closed = who == Nobody && !open.Contains(address);
                var refused = address == "/login/code" && who != Nobody ? answer.Location == "/" // the filter comes first
                    : status == No ? answer.Status == HttpStatusCode.Forbidden
                    : closed ? answer.Location == "/login"
                    : answer.Status == HttpStatusCode.BadRequest;
                if (!refused)
                {
                    wrong.Add($"{address} for {who}: {answer.Status} {answer.Location}");
                }
            }
        }

        Repository.Clean(wrong);
    }

    [DbFact]
    public async Task An_action_that_does_not_exist_is_refused()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Handler"));
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync("/account?handler=Nothing")).Status);
        var token = await browser.TokenAsync("/account");
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account?handler=Nothing", token)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/sessions", token)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/about", token)).Status);
    }

    [DbFact]
    public async Task The_sign_in_leads_back_to_where_somebody_wanted_to_go_and_never_to_another_site()
    {
        var person = await app.AddPersonAsync("Return");
        foreach (var (wish, target) in new[] { ("/about", "/about"), ("//example.com", "/"), ("https://example.com/", "/"), ("/\\example.com", "/") })
        {
            using var browser = app.Browser();
            var answer = await browser.FillAsync("/login?returnUrl=" + Uri.EscapeDataString(wish), ("Email", person.Email), ("Password", TestApp.Password));
            Assert.Equal(target, answer.Location);
        }

        using var stranger = app.Browser();
        Assert.Equal("/login?returnUrl=%2Faccount%2Fsessions%3Fx%3D1", (await stranger.GetAsync("/account/sessions?x=1")).Location);
        Assert.Equal("/login", (await stranger.GetAsync("/")).Location);
    }

    /// <summary>The address with something in the places that stand for something.</summary>
    private string Real(string address, long person)
    {
        var id = address.EndsWith("/result", StringComparison.Ordinal) || address.EndsWith("/rows", StringComparison.Ordinal) || address.EndsWith("/files", StringComparison.Ordinal) || address.EndsWith("/{file:long}", StringComparison.Ordinal) ? _written.Delivery : address.StartsWith("/profiles", StringComparison.Ordinal) ? _written.Profile : address.StartsWith("/targets", StringComparison.Ordinal) ? app.Target : address.StartsWith("/deliveries", StringComparison.Ordinal) || address.StartsWith("/import", StringComparison.Ordinal) ? 1 : person;
        return Places().Replace(address, place => place.Value switch
        {
            "{id:long}" => id.ToString(CultureInfo.InvariantCulture),
            "{file:long}" => _written.File.ToString(CultureInfo.InvariantCulture),
            "{number:int}" => "1",
            "{token}" => "nothing",
            "{field}" => "sku",
            "{draft:long}" => "1",
            "{station=fields}" => "fields",
            "{field?}" => "all",
            _ => "new",
        });
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Places();

    private async Task<IReadOnlyList<(string Who, Browser Browser)>> EverybodyAsync()
    {
        var all = new List<(string, Browser)> { (Nobody, app.Browser()) };
        foreach (var role in Enum.GetValues<AppRole>())
        {
            all.Add((role.ToString(), await app.BrowserAsync(await app.AddPersonAsync(role + Guid.NewGuid().ToString("N")[..6], role))));
        }

        return all;
    }
}
