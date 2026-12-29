using System.Diagnostics;
using System.Globalization;
using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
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

    /// <summary>A button that solves an error looks at all rows with and without it before it stores anything. A rule that keeps the last one of several needs a look of its own for each of the two.</summary>
    [SpeedTheory]
    [InlineData("solve.csv", false)]
    [InlineData("solve-last.csv", true)]
    [InlineData("solve.xlsx", false)]
    [InlineData("solve-last.xlsx", true)]
    public async Task An_error_is_solved_in_a_large_list(string name, bool keepsLast)
    {
        var person = await app.AddPersonAsync(name, AppRole.Editor);
        var draft = await app.BeginAsync(person, name, name.EndsWith(".csv", StringComparison.Ordinal) ? Csv() : Xlsx(), name);
        await app.ChangeAsync(person, draft, content => content with { Profile = content.Profile with { RowRules = [new DropWhen(new Condition("Merkmal 11", Comparison.Is, "Wert 3"))], ResultRules = keepsLast ? [new DropRepeated("sku", Occurrence.Last)] : [] } });
        await ExactAsync(person, draft);
        var found = await app.FoundAsync(person, draft, "price_net", ProblemCode.NotANumber);
        var clock = Stopwatch.StartNew();
        var result = await app.BenchAsync(service => service.SolveAsync(person, draft, 2, found.Finding, found.Advice.First(advice => advice.Solves)));
        var time = clock.Elapsed.TotalSeconds;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name}, {Rows} x 20: {result.Rows} rows solved after {time:0.0} s"));
        Assert.Equal(new SolutionResult(found.Finding.Rows), result);
        Assert.True(time < 4 * Patience, $"It takes {time} s.");
    }

    /// <summary>All rows into three files. The goals are 30 s and the same 600 MB; the page has to know all the time how far it is.</summary>
    [SpeedTheory]
    [InlineData("out.csv", false)]
    [InlineData("ruled.csv", true)]
    [InlineData("out.xlsx", false)]
    [InlineData("ruled.xlsx", true)]
    public async Task A_large_list_goes_out_into_three_files(string name, bool hasRules)
    {
        var person = await app.AddPersonAsync(name, AppRole.Editor);
        var draft = await app.BeginAsync(person, name, name.EndsWith(".csv", StringComparison.Ordinal) ? Csv() : Xlsx(), name);
        await app.BenchAsync(service => service.ChangeAsync(person, draft, 1, (content, _) => ProfileEdit.AddStep(ProfileEdit.AddStep(content, "currency", new FixedValue("EUR"), out var _1), "tax_rate", new FixedValue("19"), out var _2)));
        if (hasRules)
        {
            await app.ChangeAsync(person, draft, content => content with
            {
                Profile = content.Profile with
                {
                    RowRules = [new DropWhen(new Condition("Merkmal 11", Comparison.Is, "Wert 3"))],
                    ResultRules = [new DropRepeated("sku", Occurrence.Last), new ReportHigher(["price_net"], "price_list")],
                },
            });
        }

        var view = await app.OutputAsync(person, draft);
        Assert.True(view.Count.Tally!.Good > 0);
        Assert.Equal(hasRules, view.Count.Tally.Dropped > 0);
        var saved = await app.SaveAsync(person, draft, new SaveOrder(view.Draft.Revision, PutOut: true, view.Output!.Seen));
        var clock = Stopwatch.StartNew();
        var work = app.WorkAsync("files");
        var seen = new HashSet<(int File, int Percent)>();
        while (!work.IsCompleted)
        {
            if ((await app.ResultAsync(person, saved.Delivery!.Value)).Progress is { } progress)
            {
                seen.Add((progress.File, progress.Percent));
            }

            await Task.Delay(100);
        }

        await work;
        var time = clock.Elapsed.TotalSeconds;
        var result = await app.ResultAsync(person, saved.Delivery!.Value);
        Assert.Equal(Rows, result.Run!.Good + result.Run.HeldBack + result.Run.Dropped);
        Assert.Equal(3, result.Files.Count(file => file.OutputKey is not null));
        Assert.All(result.Files.Where(file => file.OutputKey is not null), file => Assert.Equal(result.Run.Good, file.Rows));
        using var process = Process.GetCurrentProcess();
        var memory = process.PeakWorkingSet64 / 1024 / 1024;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name}, {Rows} x 20 into three files with {result.Files.Sum(file => file.Size) / 1024 / 1024} MB: {time:0.0} s, {result.Run.HeldBack} rows held back, {result.Run.Dropped} left out by {result.Run.Rules.Count} rules, {seen.Count} steps of progress seen, at most {memory} MB with the test beside it"));
        Assert.True(seen.Count > 5, "The progress stands still.");
        Assert.True(time < 30 * Patience, $"It takes {time} s.");
        Assert.True(memory < 600 * Patience, $"{memory} MB.");
    }

    /// <summary>The next list of a supplier who is known: read, recognised, compared with the last one and written, without anybody looking at it.</summary>
    [SpeedTheory]
    [InlineData("known.csv")]
    [InlineData("known.xlsx")]
    public async Task The_next_large_list_goes_out_by_itself(string name)
    {
        var person = await app.AddPersonAsync(name, AppRole.Editor);
        var list = name.EndsWith(".csv", StringComparison.Ordinal) ? Csv() : Xlsx();
        var draft = await app.BeginAsync(person, name, list, name);
        await app.BenchAsync(service => service.ChangeAsync(person, draft, 1, (content, _) => ProfileEdit.AddStep(ProfileEdit.AddStep(content, "currency", new FixedValue("EUR"), out var _1), "tax_rate", new FixedValue("19"), out var _2)));
        await app.SaveAsync(person, draft);
        await app.WorkAsync("files");
        var sent = Assert.Single((await app.SendAsync(person, (name, list))).Added);
        var clock = Stopwatch.StartNew();
        Assert.True(await app.NextAsync());
        var read = clock.Elapsed.TotalSeconds;
        clock.Restart();
        Assert.True(await app.NextAsync());
        var time = clock.Elapsed.TotalSeconds;
        var delivery = await app.DeliveryAsync(sent);
        Assert.Equal((DeliveryState.Done, delivery.RunId), (delivery.State, delivery.WrittenRunId));
        var kept = await app.WithDbAsync(db => db.Database.SqlQuery<int>($"""select pg_column_size("Articles") as "Value" from "DeliveryRun" where "Id" = {delivery.RunId}""").SingleAsync()) / 1024;
        using var process = Process.GetCurrentProcess();
        var memory = process.PeakWorkingSet64 / 1024 / 1024;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name}, {Rows} x 20: {kept} KB of articles kept for the next list, read and recognised after {read:0.0} s, judged and written into three files after {time:0.0} s, at most {memory} MB with the test beside it"));
        Assert.True(time < 40 * Patience, $"It takes {time} s.");
        Assert.True(memory < 600 * Patience, $"{memory} MB.");
        Assert.True(kept < 400, $"{kept} KB.");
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
