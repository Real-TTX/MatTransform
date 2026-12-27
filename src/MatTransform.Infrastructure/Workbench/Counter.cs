using MatTransform.Core;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Engine.Reading;
using MatTransform.Infrastructure.Files;
using Microsoft.Extensions.Logging;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>
/// Counts behind the pages of the workbench. A change is shown at once with some rows, and the numbers for all of them follow. A new change of the same draft breaks the old count off, and
/// the last few results stay, so taking a change back is exact at once. All of it is a cache: what is gone is counted again.
/// </summary>
public sealed class Counter(OpenFiles files, RunGate gate, TimeProvider clock, ILogger<Counter> program) : IDisposable
{
    private const int MostResults = 4;
    private const int MostDrafts = 20;

    private readonly Lock _lock = new();
    private readonly Dictionary<long, Counts> _drafts = [];

    /// <summary>Begins to count, unless the same is being counted or known already.</summary>
    internal CountJob Start(long draft, KnownFile file, RunInput input)
    {
        var key = EngineJson.HashOf(new { file.Delivery, Input = input.InputHash() });
        lock (_lock)
        {
            if (!_drafts.TryGetValue(draft, out var counts))
            {
                _drafts.Add(draft, counts = new Counts());
            }

            counts.LastUsed = clock.GetUtcNow();
            if (counts.Jobs.Find(job => job.Key == key && job.IsLasting) is { } known)
            {
                counts.Jobs.Remove(known);
                counts.Jobs.Add(known);
                counts.StopAllBut(known);
                return known;
            }

            var next = new CountJob(key, file, input);
            counts.StopAllBut(next);
            counts.Jobs.Add(next);
            counts.Trim(MostResults + 1);
            foreach (var old in _drafts.OrderByDescending(one => one.Value.LastUsed).Skip(MostDrafts).ToList())
            {
                Remove(old.Key);
            }

            _ = Task.Run(() => RunAsync(next));
            return next;
        }
    }

    /// <summary>The numbers that were right before the last change; nothing when there were none.</summary>
    internal Tally? LastOf(long draft)
    {
        lock (_lock)
        {
            return _drafts.TryGetValue(draft, out var counts) ? counts.Jobs.FindLast(job => job.Result is not null)?.Result : null;
        }
    }

    /// <summary>The draft is about to go.</summary>
    internal void Forget(long draft)
    {
        lock (_lock)
        {
            Remove(draft);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var draft in _drafts.Keys.ToList())
            {
                Remove(draft);
            }
        }
    }

    private void Remove(long draft)
    {
        if (_drafts.Remove(draft, out var counts))
        {
            counts.StopAllBut(null);
        }
    }

    /// <summary>Goes over all rows of a file for something else than the numbers, with the same limits.</summary>
    /// <param name="opened">Gets the file before it waits for its turn.</param>
    internal async Task<T> ReadAsync<T>(KnownFile known, ReadOptions options, Func<OpenFile, SourceTable, T> read, CancellationToken cancel, Action<OpenFile>? opened = null)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var rented = await files.RentAsync(known, options, stop.Token);
        var file = rented.File;
        opened?.Invoke(file);
        using var place = await gate.EnterAsync(GatePlace.Person, file.IsHeavy, stop.Token);
        stop.CancelAfter(TimeSpan.FromSeconds(Limits.ReadingSeconds)); // waiting for a place does not count
        return await file.ReadAsync(table => read(file, table), stop.Token);
    }

    private async Task RunAsync(CountJob job)
    {
        try
        {
            var fill = job.Input.FillHash();
            job.End(await ReadAsync(job.File, job.Input.Profile.Reading, (file, table) => Tallying.Run(table, job.Input, Watched(table.Rows(), job), (row, filled) => file.Kept.Add(row, filled, fill)), job.Stop.Token, file => job.Open(file.RowCount)));
        }
        catch (Exception ex)
        {
            if (CountFailure.Of(ex) is null)
            {
                program.LogError(ex, "Counting the rows of the delivery {Delivery} has failed.", job.File.Delivery);
            }

            job.Fail(ex);
        }
    }

    private static IEnumerable<SourceRow> Watched(IEnumerable<SourceRow> rows, CountJob job)
    {
        foreach (var row in rows)
        {
            job.Count();
            yield return row;
        }
    }

    /// <summary>What is known about one draft, the newest at the end.</summary>
    private sealed class Counts
    {
        public List<CountJob> Jobs { get; } = [];

        public DateTimeOffset LastUsed { get; set; }

        /// <summary>What is stopped was asked with a profile that nobody has any more.</summary>
        public void StopAllBut(CountJob? one)
        {
            foreach (var job in Jobs.Where(job => job != one && (!job.Done.IsCompleted || !job.IsLasting)).ToList())
            {
                job.Stop.Cancel();
                Jobs.Remove(job);
            }
        }

        public void Trim(int most)
        {
            while (Jobs.Count > most)
            {
                Jobs.RemoveAt(0);
            }
        }
    }
}
