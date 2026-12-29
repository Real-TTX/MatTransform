using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Settings;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Services.Files;

/// <summary>Files stay open for whoever works with them, and never too many of them.</summary>
public sealed class OpenFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mattransform-").FullName;
    private readonly MovedClock _clock = new();
    private readonly RunGate _gate = new();
    private readonly FileStore _store;
    private readonly OpenFiles _files;

    public OpenFilesTests()
    {
        _store = new FileStore(new FixedSettings(null, null, null, _folder), _clock);
        _files = new OpenFiles(_store, _gate, _clock);
    }

    public void Dispose()
    {
        _files.Dispose();
        _gate.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>Somebody has emptied the volume, or a cleaner has taken an empty folder for left over.</summary>
    [Fact]
    public async Task A_folder_for_half_files_that_is_gone_is_made_again()
    {
        await AddAsync(1, 3);
        Directory.Delete(Path.Combine(_folder, "tmp"), recursive: true);
        await AddAsync(2, 3);
        Directory.Delete(Path.Combine(_folder, "tmp"), recursive: true);
        Assert.Empty(_store.Owners());
    }

    [Fact]
    public async Task The_same_file_is_opened_once_for_everybody()
    {
        var file = await AddAsync(1, 300);
        var all = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RentAsync(file)));
        Assert.All(all, one => Assert.Same(all[0].File, one.File));
        Assert.Equal((200, "FK-10001"), (all[0].File.Start.Count, all[0].File.Start[0].Cells[0].AsText()));
        using var other = await _files.RentAsync(file, new ReadOptions { HeaderRow = 0 }, CancellationToken.None);
        Assert.NotSame(all[0].File, other.File);

        var counts = await Task.WhenAll(all.Select(one => one.File.ReadAsync(table => table.Rows().Count(), CancellationToken.None)));
        Assert.Equal([300, 300, 300, 300, 300], counts);
        Array.ForEach(all, one => one.Dispose());
    }

    [Fact]
    public async Task What_nobody_uses_is_closed_after_ten_minutes()
    {
        using var used = await RentAsync(await AddAsync(1));
        (await RentAsync(await AddAsync(2))).Dispose();
        _clock.Move(TimeSpan.FromMinutes(9));
        _files.CloseIdle();
        Assert.Equal(2, _files.Count);
        _clock.Move(TimeSpan.FromMinutes(2));
        _files.CloseIdle();
        Assert.Equal(1, _files.Count);
        Assert.Equal(3, await used.File.ReadAsync(table => table.Rows().Count(), CancellationToken.None));
    }

    [Fact]
    public async Task There_are_never_too_many_and_the_oldest_goes_first()
    {
        for (var id = 1; id <= OpenFiles.Most + 1; id++)
        {
            (await RentAsync(await AddAsync(id))).Dispose();
            _clock.Move(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(OpenFiles.Most, _files.Count);
        (await RentAsync(await AddAsync(20, json: true))).Dispose();
        (await RentAsync(new KnownFile(20, "a.json", FileKind.Json, OpenFiles.MostJson / 4), new ReadOptions { List = "articles" })).Dispose();
        Assert.Equal(1, _files.Count); // both together are too much
    }

    [Fact]
    public async Task A_deleted_file_can_be_read_to_the_end_and_never_again()
    {
        var file = await AddAsync(1);
        var rented = await RentAsync(file);
        _files.Forget(1);
        _store.Delete(1);
        Assert.Equal(0, _files.Count);
        Assert.Equal(3, await rented.File.ReadAsync(table => table.Rows().Count(), CancellationToken.None));
        rented.Dispose();
        await Assert.ThrowsAnyAsync<IOException>(() => RentAsync(file));
        Assert.Equal(0, _files.Count);
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_this_way_is_not_kept()
    {
        var file = await AddAsync(1, json: true);
        await Assert.ThrowsAsync<ReadException>(() => _files.RentAsync(file, new ReadOptions { List = "missing" }, CancellationToken.None));
        Assert.Equal(0, _files.Count);
    }

    [Fact]
    public async Task Whoever_goes_stops_the_reading_and_not_the_file()
    {
        using var rented = await RentAsync(await AddAsync(1, 20_000));
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rented.File.ReadAsync(table => table.Rows().Select(row =>
        {
            stop.Cancel();
            return row.Number;
        }).Count(), stop.Token));
        Assert.Equal(20_000, await rented.File.ReadAsync(table => table.Rows().Count(), CancellationToken.None));
    }

    [Fact]
    public async Task A_heavy_file_is_alone()
    {
        var jobs = await _gate.EnterAsync(GatePlace.Jobs, heavy: false, CancellationToken.None);
        var person = await _gate.EnterAsync(GatePlace.Person, heavy: false, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)); // the two do not wait for each other
        var heavy = _gate.EnterAsync(GatePlace.Person, heavy: true, CancellationToken.None);
        jobs.Dispose();
        jobs.Dispose();
        await Task.Delay(50);
        Assert.False(heavy.IsCompleted);
        person.Dispose();
        var alone = await heavy.WaitAsync(TimeSpan.FromSeconds(5));

        using var patience = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _gate.EnterAsync(GatePlace.Jobs, heavy: true, patience.Token));
        alone.Dispose();
        (await _gate.EnterAsync(GatePlace.Jobs, heavy: true, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    [Fact]
    public void Of_kept_rows_the_first_ones_go_and_giants_never_come()
    {
        var kept = new KeptRows();
        for (var i = 1; i <= KeptRows.MostRows + 1; i++)
        {
            Add(new SourceRow(i, [Value.Of("x")]));
        }

        Add(new SourceRow(99_999, [Value.Of(new string('x', KeptRows.LongestRow + 1))]));
        Assert.Equal((null, 2, null), (kept.Find(1)?.Number, kept.Find(2)?.Number, kept.Find(99_999)?.Number));
        Add(new SourceRow(88_888, new Value[KeptRows.MostCells]));
        Assert.Equal((null, 88_888), (kept.Find(KeptRows.MostRows)?.Number, kept.Find(88_888)?.Number));

        void Add(SourceRow row) => kept.Add(row, row, null);
    }

    [Fact]
    public void A_filled_row_belongs_to_the_rules_that_have_filled_it()
    {
        var kept = new KeptRows();
        var (row, filled) = (new SourceRow(1, [Value.Empty]), new SourceRow(1, [Value.Of("Zangen")]));
        kept.Add(row, row, null);
        Assert.Equal((Value.Empty, Value.Empty, null), (kept.Find(1)!.Cells[0], kept.Find(1, null)!.Cells[0], kept.Find(1, "a")));
        kept.Add(row, filled, "a");
        Assert.Equal((Value.Empty, Value.Empty, "Zangen", null), (kept.Find(1)!.Cells[0], kept.Find(1, null)!.Cells[0], kept.Find(1, "a")!.Cells[0].AsText(), kept.Find(1, "b")));
    }

    private async Task<KnownFile> AddAsync(long id, int rows = 3, bool json = false)
    {
        var content = json ? Lists.Json(rows) : Lists.Csv(rows);
        _store.Keep((await _store.ReceiveAsync(new MemoryStream(content), content.Length, CancellationToken.None))!, id);
        return new KnownFile(id, json ? "a.json" : "a.csv", json ? FileKind.Json : FileKind.Delimited, content.Length);
    }

    private Task<RentedFile> RentAsync(KnownFile file, ReadOptions? options = null) => _files.RentAsync(file, options ?? ReadOptions.Automatic, CancellationToken.None);
}
