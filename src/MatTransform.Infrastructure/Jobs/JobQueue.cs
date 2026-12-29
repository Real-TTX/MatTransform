using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Jobs;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;

namespace MatTransform.Infrastructure.Jobs;

/// <summary>
/// Takes in work that is done later. The job is saved together with the change that needs it, so there is never one without the other. The runner is woken when the request is
/// over: only then the change is there for sure.
/// </summary>
public sealed class JobQueue(AppDbContext db, JobSignal signal, TimeProvider clock) : IDisposable
{
    private readonly HashSet<string> _lanes = [];

    /// <summary>The caller saves.</summary>
    internal void Add(string kind, string lane, long? subject, string? payload)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        db.Jobs.Add(new Job { Kind = kind, Lane = lane, Subject = subject, Payload = payload, RunAt = now, CreateDate = now });
        _lanes.Add(lane);
    }

    /// <summary>For work that has its time.</summary>
    /// <param name="at">Not before that, in UTC.</param>
    internal void AddAt(DateTime at, string kind, string lane, long? subject) =>
        db.Jobs.Add(new Job { Kind = kind, Lane = lane, Subject = subject, RunAt = at, CreateDate = clock.GetUtcNow().UtcDateTime });

    /// <summary>Has a delivery calculated. The caller saves.</summary>
    internal void AddRun(long delivery, RunOrder order) => Add(RunHandler.Name, FileLane.Name, delivery, EngineJson.Write(order));

    /// <summary>For jobs that were there already and may run now.</summary>
    internal void WakeUp(string lane) => _lanes.Add(lane);

    public void Dispose()
    {
        foreach (var lane in _lanes)
        {
            signal.Wake(lane);
        }
    }
}
