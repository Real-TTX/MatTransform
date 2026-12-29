using System.Collections.Concurrent;

namespace MatTransform.Infrastructure.Jobs;

/// <summary>Wakes the runner of a lane. It only saves waiting: the runner also looks by itself every few seconds, because a job may have been made by another process.</summary>
public sealed class JobSignal
{
    private static readonly TimeSpan Glance = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _lanes = new(StringComparer.Ordinal);

    internal void Wake(string lane)
    {
        var bell = BellOf(lane);
        lock (bell)
        {
            if (bell.CurrentCount == 0) // rung once is enough for everything that waits
            {
                bell.Release();
            }
        }
    }

    internal Task WaitAsync(string lane, CancellationToken cancel) => BellOf(lane).WaitAsync(Glance, cancel);

    private SemaphoreSlim BellOf(string lane) => _lanes.GetOrAdd(lane, _ => new SemaphoreSlim(0, 1));
}
