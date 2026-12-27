using System.Diagnostics;
using System.Globalization;
using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace MatTransform.Tests.Speed;

/// <summary>
/// How long somebody waits in the workbench with a list of 200,000 rows and 20 columns. A machine may have a bad day, so it only fails far away from the goals: the answer to a change within
/// 150 ms, exact numbers within 4 s, and at most 600 MB for all of it.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class BigFileTests(SampleApp app, ITestOutputHelper output) : IClassFixture<SampleApp>
{
    private const int Rows = 200_000;
    private const int Patience = 5;
    private const int Changes = 9;

    [SpeedTheory]
    [InlineData("big.csv")]
    [InlineData("big.xlsx")]
    public async Task A_change_in_a_large_list(string name)
    {
        var person = await app.AddPersonAsync(name, AppRole.Editor);
        var id = await app.BeginAsync(person, name, name.EndsWith(".csv", StringComparison.Ordinal) ? Csv() : Xlsx(), name);
        using var browser = await app.BrowserAsync(person);
        var address = $"/workbench/{id}/fields/price_net";
        var token = await browser.TokenAsync(address);
        await ExactAsync(person, id);

        var (changes, exact) = (new List<double>(), new List<double>());
        for (var revision = 1; revision <= Changes; revision++)
        {
            var clock = Stopwatch.StartNew();
            var answer = await browser.PostAsync(address + "?handler=Put", token, ("Revision", revision.ToString(CultureInfo.InvariantCulture)), ("Offer", "RemoveText"), ("Kind", "RemoveText"), ("Text", $"x{revision}"));
            changes.Add(clock.Elapsed.TotalMilliseconds);
            Assert.Contains($"value=\"{revision + 1}\"", answer.Html, StringComparison.Ordinal);
            await ExactAsync(person, id);
            exact.Add(clock.Elapsed.TotalMilliseconds);
        }

        using var process = Process.GetCurrentProcess();
        var (middle, slowest, memory) = (changes.Order().ElementAt(Changes / 2), exact.Max(), process.PeakWorkingSet64 / 1024 / 1024);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name}, {Rows} x 20: a change {middle:0} ms (slowest {changes.Max():0} ms), exact numbers {exact.Order().ElementAt(Changes / 2) / 1000:0.0} s (slowest {slowest / 1000:0.0} s), at most {memory} MB with the test beside it"));
        Assert.True(middle < 150 * Patience, $"A change takes {middle} ms.");
        Assert.True(slowest < 4_000 * Patience, $"Exact numbers take {slowest} ms.");
        Assert.True(memory < 600 * Patience, $"{memory} MB.");
    }

    private async Task ExactAsync(Person person, long id)
    {
        var clock = Stopwatch.StartNew();
        while ((await app.WithAsync(sp => sp.GetRequiredService<WorkbenchService>().NumbersAsync(person, id, new BenchPlace(BenchStation.Fields, "price_net"), isOpen: true))).IsCounting)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromMinutes(2), "Counting does not end.");
        }
    }

    private static byte[] Csv()
    {
        var text = new StringBuilder();
        foreach (var row in Table())
        {
            text.AppendJoin(';', row.Select(cell => cell is double price ? price.ToString("#,##0.00 €", CultureInfo.GetCultureInfo("de-DE")) : cell)).Append('\n');
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static byte[] Xlsx()
    {
        using var file = new MemoryStream();
        Lists.WriteXlsx(file, Table());
        return file.ToArray();
    }

    private static IEnumerable<object[]> Table()
    {
        yield return ["Artikel-Nr.", "Bezeichnung", "EAN", "EK netto", "UVP", "Hersteller", "Warengruppe", "VPE", "Einheit", "Gewicht", .. Enumerable.Range(11, 10).Select(i => $"Merkmal {i}")];
        for (var row = 1; row <= Rows; row++)
        {
            yield return
            [
                $"FK-{row}", $"Ordner A4 breit, Farbe {row % 50}", (4_006_381_000_000 + row).ToString(CultureInfo.InvariantCulture), row % 997 == 0 ? "auf Anfrage" : 1.25 + row % 4000, 2.5 + row % 4000, "Falkner", $"Gruppe {row % 40}", row % 10 + 1, "Stück", row % 300 + 0.5,
                .. Enumerable.Range(11, 10).Select(i => (object)$"Wert {(row + i) % 90}"),
            ];
        }
    }
}
