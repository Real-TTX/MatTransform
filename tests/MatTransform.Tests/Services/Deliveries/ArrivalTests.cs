using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Engine.Reading;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>Files come in, are read and go again.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ArrivalTests(TestApp app) : IClassFixture<TestApp>
{
    public static TheoryData<string, FileKind, int> Kinds => new()
    {
        { "Falkner.csv", FileKind.Delimited, 6 },
        { "Falkner.xlsx", FileKind.Excel, 6 },
        { "Falkner.xls", FileKind.Excel, 6 },
        { "Lindvogel.json", FileKind.Json, 3 },
        { "Pellin.xml", FileKind.Xml, 3 },
    };

    [DbTheory]
    [MemberData(nameof(Kinds))]
    public async Task Every_kind_of_list_arrives_with_its_rows_and_columns(string name, FileKind kind, int columns)
    {
        var checker = await PersonAsync();
        var delivery = await app.ReadAsync(checker, name, Content(name));
        Assert.Equal((DeliveryState.Choosing, kind, 3, columns, name), (delivery.State, delivery.Kind!.Value, delivery.Rows!.Value, delivery.ColumnCount!.Value, delivery.FileName));
        Assert.Equal(columns, delivery.Found!.Columns.Count);
        Assert.All(delivery.Found.Columns, column => Assert.Equal(3, column.Filled));
        Assert.Equal(["FK-10001", "FK-10002", "FK-10003"], delivery.Found.Columns[0].Samples.Select(sample => sample.Text));

        var view = await app.DeliveriesAsync(service => service.GetAsync(checker, delivery.Id));
        Assert.Equal(["3 Zeilen gelesen", "Von Hand importiert"], view.History.Select(line => line.Text));
        Assert.Equal([null, checker.Name], view.History.Select(line => line.Who));
        await using var original = (await app.DeliveriesAsync(service => service.OriginalAsync(checker, delivery.Id))).Content;
        using var copy = new MemoryStream();
        await original.CopyToAsync(copy);
        Assert.Equal(Content(name), copy.ToArray());
    }

    /// <summary>What was found is worth nothing when the next file of the same supplier is read at another place.</summary>
    [DbTheory]
    [InlineData("Lindvogel.json", "articles")]
    [InlineData("Pellin.xml", "catalog/articles/article")]
    [InlineData("Falkner.xlsx", "Preise")]
    public async Task The_list_that_was_found_is_found_again_in_the_next_file(string name, string list)
    {
        var delivery = await app.ReadAsync(await PersonAsync(), name, Content(name));
        Assert.Equal(list, delivery.Found!.List);
        using var next = new MemoryStream(Content(name, rows: 1));
        using var table = SourceTable.Open(next, name, new ReadOptions { List = delivery.Found.List });
        Assert.Equal(delivery.Found.Columns.Select(column => column.Name), table.Columns.Select(column => column.Name));
        Assert.Equal(1, table.RowCount);
    }

    [DbFact]
    public async Task Five_files_at_once_all_arrive()
    {
        var checker = await PersonAsync();
        var arrival = await app.SendAsync(checker, [.. Enumerable.Range(1, 5).Select(i => ($"Tannhof {i}.csv", Lists.Csv(i)))]);
        await Task.WhenAll(app.WorkAsync("files"), app.WorkAsync("files"));
        Assert.Empty(arrival.Refused);
        Assert.Equal([1, 2, 3, 4, 5], await app.WithDbAsync(db => db.Deliveries.Where(x => arrival.Added.Contains(x.Id) && x.State == DeliveryState.Choosing).OrderBy(x => x.Id).Select(x => x.Rows).ToListAsync()));
    }

    [DbFact]
    public async Task A_refused_file_does_not_keep_the_others_out()
    {
        var checker = await PersonAsync();
        var files = Enumerable.Range(1, 11).Select(i => new SentFile($"{i}.csv", 10, () => new MemoryStream(Lists.Csv(i)))).Prepend(new SentFile("groß.csv", 100 * 1024 * 1024 + 1, () => Stream.Null)).ToList();
        var arrival = await app.DeliveriesAsync(service => service.AddAsync(checker, files));
        Assert.Equal(10, arrival.Added.Count);
        Assert.Equal([("groß.csv", "Rule.FileTooLarge"), ("11.csv", "Rule.TooManyFiles")], arrival.Refused.Select(file => (file.Name, file.Reason)));
        Assert.Equal("Rule.FileMissing", (await Assert.ThrowsAsync<RuleException>(() => app.SendAsync(checker))).Key);
    }

    [DbFact]
    public async Task On_a_full_disk_nothing_arrives()
    {
        var checker = await PersonAsync();
        var store = await app.WithAsync(sp => Task.FromResult(sp.GetRequiredService<FileStore>()));
        var free = store.Free;
        store.Free = () => Limits.FreeSpace;
        try
        {
            Assert.Equal("Rule.DiskFull", Assert.Single((await app.SendAsync(checker, ("a.csv", Lists.Csv()))).Refused).Reason);
            Assert.False(await app.DeliveriesAsync(service => Task.FromResult(service.HasRoomFor(1))));
        }
        finally
        {
            store.Free = free;
        }
    }

    [DbFact]
    public async Task The_same_content_names_the_delivery_before_it()
    {
        var checker = await PersonAsync();
        var first = await app.ReadAsync(checker, "Tannhof Januar.csv", Lists.Csv(77));
        var second = await app.ReadAsync(checker, "Tannhof Februar.csv", Lists.Csv(77));
        Assert.Null((await app.DeliveriesAsync(service => service.GetAsync(checker, first.Id))).Before);
        Assert.Equal(first.Id, (await app.DeliveriesAsync(service => service.GetAsync(checker, second.Id))).Before!.Id);
    }

    [DbFact]
    public async Task The_list_can_be_searched_and_narrowed_down()
    {
        var checker = await PersonAsync();
        await app.ReadAsync(checker, "Suche_100%.csv", Lists.Csv());
        await app.ReadAsync(checker, "Suche_kaputt.pdf", "%PDF-1.7"u8.ToArray());
        await app.SendAsync(checker, ("Suche_wartet.csv", Lists.Csv()));
        Assert.Equal(["Suche_wartet.csv", "Suche_kaputt.pdf", "Suche_100%.csv"], await FindAsync(DeliveryFilter.All, "suche_"));
        Assert.Equal(["Suche_100%.csv"], await FindAsync(DeliveryFilter.Open, "SUCHE"));
        Assert.Equal(["Suche_kaputt.pdf"], await FindAsync(DeliveryFilter.Unreadable, "suche"));
        Assert.Equal(["Suche_100%.csv"], await FindAsync(DeliveryFilter.All, "0%"));
        Assert.Equal(await app.WithDbAsync(db => db.Deliveries.CountAsync(x => x.State == DeliveryState.Choosing)), await app.DeliveriesAsync(service => service.CountOpenAsync(checker)));
        await app.WorkAsync("files");

        async Task<IEnumerable<string>> FindAsync(DeliveryFilter filter, string search) => (await app.DeliveriesAsync(service => service.ListAsync(checker, filter, search, 1))).Rows.Select(line => line.FileName);
    }

    [DbFact]
    public async Task Deleting_takes_the_file_along_and_leaves_the_log()
    {
        var checker = await PersonAsync();
        var waits = Assert.Single((await app.SendAsync(checker, ("Pellin.csv", Lists.Csv()))).Added);
        Assert.Equal("Rule.StillReading", (await Assert.ThrowsAsync<RuleException>(() => app.DeliveriesAsync(service => service.DeleteAsync(checker, waits)))).Key);
        await app.WorkAsync("files");
        var store = await app.WithAsync(sp => Task.FromResult(sp.GetRequiredService<FileStore>()));
        await store.Open(waits).DisposeAsync();

        Assert.Null(await app.DeliveriesAsync(service => service.DeleteAsync(checker, waits))); // it has taught nobody anything
        Assert.Throws<DirectoryNotFoundException>(() => store.Open(waits));
        await Assert.ThrowsAsync<NotFoundException>(() => app.DeliveriesAsync(service => service.GetAsync(checker, waits)));
        await Assert.ThrowsAsync<NotFoundException>(() => app.DeliveriesAsync(service => service.OriginalAsync(checker, waits)));
        Assert.Equal([LogAction.FileImported, LogAction.FileRead, LogAction.DeliveryDeleted], (await app.LogAsync()).Where(line => line.Values[0] == "Pellin.csv").Select(line => line.Action));
    }

    [DbFact]
    public async Task Whoever_may_only_look_changes_nothing()
    {
        var checker = await PersonAsync();
        var viewer = await PersonAsync(AppRole.Viewer);
        var delivery = await app.ReadAsync(checker, "Falkner.csv", Lists.Csv());
        await app.DeliveriesAsync(service => service.GetAsync(viewer, delivery.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.SendAsync(viewer, ("a.csv", Lists.Csv())));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.DeliveriesAsync(service => service.DeleteAsync(viewer, delivery.Id)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.DeliveriesAsync(service => service.RetryAsync(viewer, delivery.Id)));

        // and whoever has lost the right since the page was opened
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == checker.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Viewer)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.SendAsync(checker, ("a.csv", Lists.Csv())));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.DeliveriesAsync(service => service.DeleteAsync(checker, delivery.Id)));
    }

    [Theory]
    [InlineData(@"C:\Listen\Preise.csv", "Preise.csv")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData(" Preise\n\t2027.csv ", "Preise  2027.csv")]
    [InlineData("Listen/", "?")]
    [InlineData(null, "?")]
    public void Of_a_name_only_the_last_part_stays(string? sent, string name) => Assert.Equal(name, UploadName.Of(sent));

    [Fact]
    public void A_name_that_is_too_long_keeps_its_ending()
    {
        var name = UploadName.Of(new string('a', 300) + ".xlsx");
        Assert.Equal((255, true), (name.Length, name.EndsWith("a….xlsx", StringComparison.Ordinal)));
    }

    private static byte[] Content(string name, int rows = 3) => Path.GetExtension(name) switch
    {
        ".xlsx" => Lists.Xlsx(rows),
        ".xls" => Lists.Xls(rows),
        ".json" => Lists.Json(rows),
        ".xml" => Lists.Xml(rows),
        _ => Lists.Csv(rows),
    };

    private Task<Person> PersonAsync(AppRole role = AppRole.Checker) => app.AddPersonAsync("D" + Guid.NewGuid().ToString("N")[..8], role);
}
