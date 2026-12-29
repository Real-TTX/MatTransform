using MatTransform.Core;
using MatTransform.Core.Bench;
using MatTransform.Engine.Reading;

namespace MatTransform.Infrastructure.Files;

/// <summary>The file of a delivery that was read before, so opening it cannot come as a surprise any more.</summary>
internal sealed record KnownFile(long Delivery, string Name, FileKind Kind, long Size);

/// <summary>A price list that stays open for a while, so that whoever works with it does not wait for it each time.</summary>
internal sealed class OpenFile : IDisposable
{

    private readonly WatchedStream _stream;
    private readonly SourceTable _table;
    private readonly SemaphoreSlim _reading = new(1);

    private OpenFile(WatchedStream stream, SourceTable table, bool isHeavy)
    {
        (_stream, _table, IsHeavy) = (stream, table, isHeavy);
        Start = [.. table.Rows().Take(Tallying.FirstLook)];
    }

    /// <summary>Asked with every row and with every piece of the file.</summary>
    private CancellationToken Stop
    {
        set => (_stream.Stop, _table.Stop) = (value, value);
    }

    public int RowCount => _table.RowCount;

    /// <summary>Nothing else may be read beside it, see <see cref="FileCheck"/>.</summary>
    public bool IsHeavy { get; }

    /// <summary>The first rows below the header.</summary>
    public IReadOnlyList<SourceRow> Start { get; }

    /// <summary>Other rows that somebody has come across.</summary>
    public KeptRows Kept { get; } = new();

    /// <summary>Opens the file and takes the stream over, also when it does not work.</summary>
    /// <exception cref="ReadException">The file cannot be read this way.</exception>
    public static OpenFile Open(Stream stream, string name, ReadOptions options, bool isHeavy, CancellationToken stop)
    {
        var watched = new WatchedStream(stream) { Stop = stop };
        SourceTable? table = null;
        try
        {
            table = SourceTable.Open(watched, name, options, Limits.Cells, stop);
            return new OpenFile(watched, table, isHeavy) { Stop = CancellationToken.None };
        }
        catch
        {
            table?.Dispose();
            watched.Dispose();
            throw;
        }
    }

    /// <summary>Works with the table. The file has only one place where it is read, so one after the other.</summary>
    /// <param name="read">Must not hand out rows that are still to be read.</param>
    public async Task<T> ReadAsync<T>(Func<SourceTable, T> read, CancellationToken cancel)
    {
        await _reading.WaitAsync(cancel);
        try
        {
            Stop = cancel;
            return await Task.Run(() => read(_table), cancel);
        }
        finally
        {
            Stop = CancellationToken.None;
            _reading.Release();
        }
    }

    /// <summary>Works with rows that are here already. That goes at once, also while somebody reads the file.</summary>
    /// <param name="look">Must not read rows of the table.</param>
    public T Look<T>(Func<SourceTable, T> look) => look(_table);

    public void Dispose()
    {
        _table.Dispose();
        _stream.Dispose();
        _reading.Dispose();
    }
}
