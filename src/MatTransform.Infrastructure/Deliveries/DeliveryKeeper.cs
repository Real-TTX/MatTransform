using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Jobs;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>Looks after what a crash or a restored database leaves behind.</summary>
internal sealed class DeliveryKeeper(AppDbContext db, JobQueue jobs, FileStore store, ILogger<DeliveryKeeper> log)
{
    public async Task CareAsync(CancellationToken cancel)
    {
        await WakeAsync(cancel);
        await ClearHalfAsync(cancel);
        var aside = await store.ClearAsync(numbers => FilesOfAsync(numbers, cancel));
        if (aside > 0)
        {
            log.LogWarning("{Count} files belong to no delivery of this database. They were moved to the folder \"left\" and stay there for a month.", aside);
        }
    }

    /// <summary>A program that died while it wrote has left half files. They were written by a job that nobody is working on any more, so nobody waits a day for them.</summary>
    private async Task ClearHalfAsync(CancellationToken cancel)
    {
        var owners = store.Owners(); // first these, then the jobs: whoever begins in between is not among them
        if (owners.Count > 0)
        {
            var working = await db.Jobs.AsNoTracking().Where(x => x.Kind == RunHandler.Name && x.State == JobState.Running).ToListAsync(cancel);
            store.ClearHalf(owners.Except(working.Select(RunHandler.OwnerOf)).ToHashSet(StringComparer.Ordinal));
        }
    }

    private async Task<IReadOnlyDictionary<long, IReadOnlySet<string>>> FilesOfAsync(IReadOnlyList<long> deliveries, CancellationToken cancel)
    {
        var there = await db.Deliveries.Where(x => deliveries.Contains(x.Id)).Select(x => x.Id).ToListAsync(cancel);
        var files = await db.Files.Join(db.Runs, file => file.RunId, run => run.Id, (file, run) => new { run.DeliveryId, file.StoredAs }).Where(x => deliveries.Contains(x.DeliveryId)).ToListAsync(cancel);
        var names = files.ToLookup(file => file.DeliveryId, file => file.StoredAs);
        return there.ToDictionary(id => id, id => (IReadOnlySet<string>)names[id].ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>A delivery that is being worked on and has no job would wait for ever. One that was to be written is only calculated: nobody knows any more what the person has seen.</summary>
    private async Task WakeAsync(CancellationToken cancel)
    {
        var lost = await db.Deliveries
            .Where(x => DeliveryStates.Busy.Contains(x.State) && !db.Jobs.Any(job => (job.Kind == ReadHandler.Name || job.Kind == RunHandler.Name) && job.Subject == x.Id && job.State != JobState.Failed))
            .Select(x => new { x.Id, x.State }).ToListAsync(cancel);
        foreach (var one in lost)
        {
            if (one.State == DeliveryState.Reading)
            {
                jobs.Add(ReadHandler.Name, FileLane.Name, one.Id, null);
            }
            else
            {
                jobs.AddRun(one.Id, RunOrder.Judge(Languages.German));
            }
        }

        await db.SaveChangesAsync(cancel);
    }
}
