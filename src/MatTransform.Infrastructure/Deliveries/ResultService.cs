using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What was calculated for a delivery.</summary>
/// <param name="Run">The newest calculation; nothing when there was none.</param>
/// <param name="Written">The one whose files lie there.</param>
/// <param name="Files">The files of <paramref name="Written"/>.</param>
/// <param name="Progress">How far the calculation is that runs at this moment.</param>
public sealed record DeliveryResult(DeliveryRun? Run, DeliveryRun? Written, IReadOnlyList<OutputFile> Files, RunState? Progress);

/// <summary>Shows results and hands out the files that were written.</summary>
public sealed class ResultService(AppDbContext db, FileStore store, RunProgress progress)
{
    /// <exception cref="NotFoundException">There is no such delivery.</exception>
    public async Task<DeliveryResult> GetAsync(Person actor, long delivery, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var one = await db.Deliveries.Where(x => x.Id == delivery).Select(x => new { x.State, x.RunId, x.WrittenRunId }).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        var runs = await db.Runs.AsNoTracking().Where(x => x.Id == one.RunId || x.Id == one.WrittenRunId).ToListAsync(cancel);
        var files = await db.Files.AsNoTracking().Where(x => x.RunId == one.WrittenRunId).OrderBy(x => x.Kind).ThenBy(x => x.Id).ToListAsync(cancel);
        return new DeliveryResult(runs.Find(run => run.Id == one.RunId), runs.Find(run => run.Id == one.WrittenRunId), files, one.State == DeliveryState.Calculating ? progress.Of(delivery) : null);
    }

    /// <summary>A file that was written. The caller closes it.</summary>
    /// <exception cref="NotFoundException">There is no such file, or it was replaced by a newer one.</exception>
    public async Task<(string Name, Stream Content)> OpenAsync(Person actor, long delivery, long file, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var one = await db.Files.Where(x => x.Id == file && db.Deliveries.Any(owner => owner.Id == delivery && owner.WrittenRunId == x.RunId)).Select(x => new { x.FileName, x.StoredAs }).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        try
        {
            return (one.FileName, store.Open(delivery, one.StoredAs));
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new NotFoundException();
        }
    }
}
