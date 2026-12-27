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
        var aside = await store.ClearAsync(async numbers => await db.Deliveries.Where(x => numbers.Contains(x.Id)).Select(x => x.Id).ToHashSetAsync(cancel));
        if (aside > 0)
        {
            log.LogWarning("{Count} files belong to no delivery of this database. They were moved to the folder \"left\" and stay there for a month.", aside);
        }
    }

    /// <summary>A delivery that is being read and has no job would wait for ever.</summary>
    private async Task WakeAsync(CancellationToken cancel)
    {
        var lost = await db.Deliveries
            .Where(x => x.State == DeliveryState.Reading && !db.Jobs.Any(job => job.Kind == ReadHandler.Name && job.Subject == x.Id && job.State != JobState.Failed))
            .Select(x => x.Id).ToListAsync(cancel);
        foreach (var id in lost)
        {
            jobs.Add(ReadHandler.Name, FileLane.Name, id, null);
        }

        await db.SaveChangesAsync(cancel);
    }
}
