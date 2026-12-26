using System.Net;
using MatTransform.Core.Rights;
using MatTransform.Tests.Structure;
using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Tests.Pages;

/// <summary>Which page opens for whom. A page that is not in the table fails here.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class AccessTests(TestApp app) : IClassFixture<TestApp>
{
    private const string Nobody = "nobody";
    private const int Ok = 200;
    private const int Away = 302;

    /// <summary>What opening an address answers: signed out, then in the order of <see cref="AppRole"/>.</summary>
    private static readonly Dictionary<string, int[]> Table = new(StringComparer.Ordinal)
    {
        ["/"] = [Away, Ok, Ok, Ok, Ok],
        ["/about"] = [Away, Ok, Ok, Ok, Ok],
        ["/account"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/email"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/password"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/sessions"] = [Away, Ok, Ok, Ok, Ok],
        ["/account/theme"] = [Away, Away, Away, Away, Away],
        ["/error"] = [404, 404, 404, 404, 404], // there is nothing to see when nothing went wrong
        ["/language"] = [Away, Away, Away, Away, Away],
        ["/login"] = [Ok, Away, Away, Away, Away],
        ["/logout"] = [Away, Away, Away, Away, Away],
        ["/register"] = [Away, Away, Away, Away, Away],
    };

    [Fact]
    public void Every_page_stands_in_the_table() => Assert.Equal(Built.Pages.Select(page => page.Address).Order(StringComparer.Ordinal), Table.Keys.Order(StringComparer.Ordinal));

    [DbFact]
    public async Task Every_page_opens_only_for_the_roles_in_the_table()
    {
        var browsers = await EverybodyAsync();
        var wrong = new List<string>();
        foreach (var (address, expected) in Table)
        {
            foreach (var ((who, browser), status) in browsers.Zip(expected))
            {
                var answer = await browser.GetAsync(address);
                if ((int)answer.Status != status)
                {
                    wrong.Add($"{address} for {who}: {(int)answer.Status} instead of {status}");
                }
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
        foreach (var address in Table.Keys.Where(address => address != "/error"))
        {
            foreach (var (who, browser) in browsers)
            {
                var answer = await browser.PostAsync(address, ("Email", "a@example.com"));
                var closed = who == Nobody && !open.Contains(address);
                if (closed ? answer.Location != "/login" : answer.Status != HttpStatusCode.BadRequest)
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
