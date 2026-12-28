using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Pages;

/// <summary>Whoever wants to delete a file that profiles still write is told which ones, before anything is asked.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class OutputInUsePageTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task An_output_in_use_says_where_and_does_not_ask()
    {
        var person = await app.AddPersonAsync("Maker", AppRole.Editor);
        var key = await app.TargetAsync(new CsvFormat(), new JsonFormat());
        var (target, output) = await app.WithDbAsync(async db =>
        {
            var one = await db.Outputs.SingleAsync(x => x.Name == "A" && db.Targets.Any(target => target.Id == x.TargetId && target.Key == key));
            return (one.TargetId, one.Id);
        });
        using var browser = await app.BrowserAsync(person);
        var page = $"/targets/{target}/outputs/{output}";
        var free = await browser.GetAsync(page);
        Assert.Contains("data-confirm-title", free.Html, StringComparison.Ordinal);

        var saved = await app.PutOutAsync(person, key, "Falkner");
        var used = await browser.GetAsync(page);
        Assert.DoesNotContain("data-confirm-title", used.Html, StringComparison.Ordinal);
        var told = await browser.SendToAsync(page + "?handler=Delete&asked=false", used);
        Assert.Contains("Falkner benutzt diese Ausgabe. Nimm sie dort zuerst heraus.", told.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"/profiles/{saved.Profile}\"", told.Html, StringComparison.Ordinal);

        // a begun one leads to where the files are chosen
        var draft = await app.BeginAsync(person, key, "Pellin");
        told = await browser.SendToAsync(page + "?handler=Delete&asked=false", await browser.GetAsync(page));
        Assert.Contains("Falkner und Pellin benutzen diese Ausgabe.", told.Text, StringComparison.Ordinal);
        Assert.Contains($"href=\"/workbench/{draft}/output\"", told.Html, StringComparison.Ordinal);

        // when the last one has gone meanwhile, the question is still to come
        await app.WithDbAsync(db => db.Drafts.ExecuteDeleteAsync());
        await app.WithDbAsync(db => db.Profiles.ExecuteDeleteAsync());
        var asks = await browser.SendToAsync(page + "?handler=Delete&asked=false", used);
        Assert.Contains("data-confirm-title", asks.Html, StringComparison.Ordinal);
        Assert.True(await app.WithDbAsync(db => db.Outputs.AnyAsync(x => x.Id == output)));
        Assert.Equal($"/targets/{target}/outputs", (await browser.SendToAsync(page + "?handler=Delete", asks)).Location);
    }
}
