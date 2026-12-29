using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>Workbooks from month to month: the names of their sheets change more often than what is in them.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WorkbookTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly (string, IEnumerable<object[]>) Terms = ("AGB", [["Es gelten unsere AGB"]]);

    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    [DbFact]
    public async Task A_sheet_may_be_called_after_the_month()
    {
        var known = await BeginAsync(Lists.Workbook(("Januar", Rows()), Terms));
        Assert.Equal((DeliveryState.Done, "", true), await SendAsync(known, Lists.Workbook(("Februar", Rows(times: 1.02)), Terms)));
        Assert.Equal((DeliveryState.Done, "", true), await SendAsync(known, Lists.Workbook(("März", Rows(times: 1.03)), Terms)));
    }

    [DbFact]
    public async Task Another_list_in_the_file_waits_once()
    {
        var known = await BeginAsync(Lists.Workbook(("Preise", Rows())));
        byte[] more = Lists.Workbook(("Preise", Rows()), ("Neuheiten", Rows(10, i => "N-" + i)));
        Assert.Equal((DeliveryState.Check, "", true), await SendAsync(known, more, putOut: true));
        Assert.Equal((DeliveryState.Done, "", true), await SendAsync(known, more));
    }

    /// <summary>Somebody has opened the list and saved it again: 001002 is 1002 now, and the shops would not find the article.</summary>
    [DbFact]
    public async Task Numbers_that_have_lost_their_zeros_wait()
    {
        var known = await BeginAsync(Lists.Workbook(("Preise", Rows(sku: i => i % 2 == 0 ? $"00{1000 + i}" : $"{7000 + i}"))));
        var (state, reasons, _) = await SendAsync(known, Lists.Workbook(("Preise", Rows(sku: i => (double)(i % 2 == 0 ? 1000 + i : 7000 + i)))));
        Assert.Equal((DeliveryState.Check, "20 of 40 compared articles have new numbers."), (state, reasons));
    }

    [DbFact]
    public async Task The_same_list_may_come_as_text()
    {
        var known = await BeginAsync(Lists.Workbook(("Preise", Rows())));
        var text = string.Join('\n', Rows().Select(row => string.Join(';', row.Select(cell => cell is double price ? price.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("de")) : cell))));
        Assert.Equal((DeliveryState.Done, ""), await known.OutcomeAsync(text));
    }

    private IEnumerable<object[]> Rows(int count = 40, Func<int, object>? sku = null, double times = 1) =>
        [["sku", "name", "gtin", "price", _tag + "a"], .. Enumerable.Range(1, count).Select(i => new object[] { sku?.Invoke(i) ?? $"F-{10000 + i}", $"Artikel {i}", "", Math.Round((50 + i) * 1.1 * times, 2), "x" })];

    private async Task<Known> BeginAsync(byte[] first)
    {
        var person = await app.AddPersonAsync("Excel" + _tag, AppRole.Editor);
        var target = await app.TargetAsync(new CsvFormat());
        await app.ForgetAsync();
        var delivery = await app.ReadAsync(person, "preise.xlsx", first);
        var saved = await app.SaveAsync(person, (await app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().BeginAsync(person, delivery.Id, "Pellin " + _tag, target))).Draft);
        await app.WorkAsync("files");
        return new Known(app, person, saved.Profile, delivery.Id, "Pellin " + _tag, _tag, target);
    }

    private async Task<(DeliveryState State, string Reasons, bool IsKnown)> SendAsync(Known known, byte[] file, bool putOut = false)
    {
        var delivery = await app.ReadAsync(known.Person, "preise.xlsx", file);
        var reasons = string.Join(" | ", (await known.RunAsync(delivery.Id)).Reasons.Where(reason => !reason.IsFormal && !reason.IsHint).Select(reason => reason.Text("en")));
        if (putOut)
        {
            await known.PutOutAsync(delivery.Id);
        }

        return (delivery.State, reasons, delivery.ProfileId == known.Profile);
    }
}
