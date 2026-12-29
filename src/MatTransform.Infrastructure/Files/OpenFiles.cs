using MatTransform.Core;
using MatTransform.Core.Documents;
using MatTransform.Engine.Reading;

namespace MatTransform.Infrastructure.Files;

/// <summary>
/// The price lists that are open at the moment. The same file with the same settings is opened once for everybody. Whoever rents one gives it back, and what nobody uses is closed: after
/// ten minutes, or as soon as there are too many.
/// </summary>
public sealed class OpenFiles : IDisposable
{
    internal const int Most = 10;

    /// <summary>JSON lies in memory as a whole and takes about four times the room it has on the disk.</summary>
    internal const long MostJson = 400L * 1024 * 1024;
    private const int JsonGrows = 4;

    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Look = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private readonly Dictionary<(long Delivery, string Options), Entry> _entries = [];
    private readonly FileStore _store;
    private readonly RunGate _gate;
    private readonly TimeProvider _clock;
    private readonly ITimer _timer;

    public OpenFiles(FileStore store, RunGate gate, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        (_store, _gate, _clock) = (store, gate, clock);
        _timer = clock.CreateTimer(_ => CloseIdle(), null, Look, Look);
    }

    internal int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <exception cref="ReadException">The file cannot be read this way.</exception>
    internal async Task<RentedFile> RentAsync(KnownFile file, ReadOptions options, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(file);
        var key = (file.Delivery, EngineJson.Write(options));
        Entry? entry;
        lock (_lock)
        {
            if (!_entries.TryGetValue(key, out entry))
            {
                entry = new Entry(file.Kind == FileKind.Json ? file.Size * JsonGrows : 0);
                _entries.Add(key, entry);
                entry.Opening = OpenAsync(file, options); // for everybody who asks for it: it goes on when the first one has left
            }

            entry.Renters++;
        }

        Trim();
        var rented = new RentedFile(() => Return(entry));
        try
        {
            rented.File = await entry.Opening.WaitAsync(cancel);
            return rented;
        }
        catch when (entry.Opening.IsFaulted || entry.Opening.IsCanceled)
        {
            Remove(key, entry); // the next one tries again
            rented.Dispose();
            throw;
        }
        catch
        {
            rented.Dispose();
            throw;
        }
    }

    /// <summary>The delivery is about to be deleted. Whoever still reads finishes, and nobody else gets the file.</summary>
    public void Forget(long delivery) => Close(entry => true, delivery);

    /// <summary>Makes room for a heavy file.</summary>
    public void CloseUnused() => Close(entry => entry.Renters == 0);

    internal void CloseIdle()
    {
        var before = _clock.GetUtcNow() - Idle;
        Close(entry => entry.Renters == 0 && entry.LastUsed < before);
    }

    public void Dispose()
    {
        _timer.Dispose();
        Close(entry => true);
    }

    private async Task<OpenFile> OpenAsync(KnownFile file, ReadOptions options)
    {
        await Task.Yield(); // whoever asks holds the lock
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(Limits.ReadingSeconds), _clock);
        var stream = _store.Open(file.Delivery);
        try
        {
            var heavy = FileCheck.Demand(stream, file.Kind);
            using var place = await _gate.EnterAsync(GatePlace.Person, heavy, limit.Token);
            if (heavy)
            {
                CloseUnused();
            }

            return OpenFile.Open(stream, file.Name, options, heavy, limit.Token);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    private void Return(Entry entry)
    {
        lock (_lock)
        {
            entry.Renters--;
            entry.LastUsed = _clock.GetUtcNow();
            if (entry is { Closed: true, Renters: 0 })
            {
                entry.End();
            }
        }

        Trim();
    }

    private void Remove((long Delivery, string Options) key, Entry entry)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var there) && there == entry)
            {
                _entries.Remove(key);
            }
        }
    }

    private void Close(Func<Entry, bool> which, long? delivery = null)
    {
        lock (_lock)
        {
            foreach (var (key, entry) in _entries.Where(one => (delivery is null || one.Key.Delivery == delivery) && which(one.Value)).ToList())
            {
                CloseOne(key, entry);
            }
        }
    }

    /// <summary>Closes the ones that were unused for the longest time until the others fit.</summary>
    private void Trim()
    {
        lock (_lock)
        {
            foreach (var (key, entry) in _entries.Where(one => one.Value.Renters == 0).OrderBy(one => one.Value.LastUsed).ToList())
            {
                if (_entries.Count <= Most && _entries.Values.Sum(one => one.Weight) <= MostJson)
                {
                    return;
                }

                CloseOne(key, entry);
            }
        }
    }

    private void CloseOne((long Delivery, string Options) key, Entry entry)
    {
        _entries.Remove(key);
        entry.Closed = true;
        if (entry.Renters == 0)
        {
            entry.End();
        }
    }

    private sealed class Entry(long weight)
    {
        public long Weight { get; } = weight;

        public Task<OpenFile> Opening { get; set; } = null!;

        public int Renters { get; set; }

        public DateTimeOffset LastUsed { get; set; }

        public bool Closed { get; set; }

        /// <summary>Closes the file, also when it is still being opened.</summary>
        public void End() => _ = Opening.ContinueWith(done => done.Result.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }
}

/// <summary>An open file for as long as somebody needs it.</summary>
internal sealed class RentedFile(Action giveBack) : IDisposable
{
    private int _back;

    public OpenFile File { get; internal set; } = null!;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _back, 1) == 0)
        {
            giveBack();
        }
    }
}
