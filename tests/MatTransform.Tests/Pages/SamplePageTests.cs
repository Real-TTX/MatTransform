using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Pages;

/// <summary>What stands there before anybody has done anything. No other test may share this installation.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SamplePageTests(SampleApp app) : IClassFixture<SampleApp>
{
    private string Target => $"/targets/{app.Target}";

    [DbFact]
    public async Task A_new_installation_shows_the_sample_with_its_fields_and_files()
    {
        using var viewer = await app.BrowserAsync(await app.AddPersonAsync("Looks"));
        Assert.Contains("Artikel für den Webshop 27 Felder · Webshop, Kasse, Archiv", (await viewer.GetAsync("/targets")).Text, StringComparison.Ordinal);
        var fields = (await viewer.GetAsync(Target)).Text;
        Assert.Contains("Felder 27", fields, StringComparison.Ordinal);
        Assert.Contains("Bestellnummer Pflicht sku Text", fields, StringComparison.Ordinal);
        Assert.Contains("Webshop CSV, 8 Felder", (await viewer.GetAsync(Target + "/outputs")).Text, StringComparison.Ordinal);
        Assert.Contains("Heißt genau wie das Feld", (await viewer.GetAsync(Target + "/words")).Text, StringComparison.Ordinal);
    }
}
