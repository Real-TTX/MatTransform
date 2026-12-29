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
/// <param name="Rest">The table with the rows of <see cref="Shown"/> that stay out.</param>
/// <param name="Progress">How far the calculation is that runs at this moment.</param>
public sealed record DeliveryResult(DeliveryRun? Run, DeliveryRun? Written, IReadOnlyList<OutputFile> Files, OutputFile? Rest, RunState? Progress)
{
    /// <summary>What the page is about: the newest calculation, unless nothing can go out of it and there is one that has.</summary>
    public DeliveryRun? Shown => ShownOf(Run, Written);

    /// <summary>Why the files could not be written anew. The old ones are still there.</summary>
    public IReadOnlyList<CheckReason> Stopped => Run is not null && Run != Shown ? Run.Reasons : [];

    /// <summary>Those of <see cref="Files"/> and <see cref="Rest"/> that the disk does not have any more.</summary>
    public required IReadOnlySet<long> Gone { get; init; }

    internal static DeliveryRun? ShownOf(DeliveryRun? run, DeliveryRun? written) => run is { IsBlocked: true } && written is not null ? written : run;
}

/// <summary>A file that was written, open to be read.</summary>
/// <param name="At">When it was written.</param>
public sealed record WrittenFile(string Name, DateTime At, Stream Content);

/// <summary>Shows results and hands out the files that were written.</summary>
public sealed class ResultService(AppDbContext db, FileStore store, RunProgress progress)
{
    /// <exception cref="NotFoundException">There is no such delivery.</exception>
    public async Task<DeliveryResult> GetAsync(Person actor, long delivery, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var one = await db.Deliveries.Where(x => x.Id == delivery).Select(x => new { x.State, x.RunId, x.WrittenRunId }).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        var runs = await db.Runs.AsNoTracking().Where(x => x.Id == one.RunId || x.Id == one.WrittenRunId).ToListAsync(cancel);
        var files = await db.Files.AsNoTracking().Where(x => x.RunId == one.RunId || x.RunId == one.WrittenRunId).OrderBy(x => x.Id).ToListAsync(cancel);
        var written = runs.Find(run => run.Id == one.WrittenRunId);
        var run = runs.Find(run => run.Id == one.RunId);
        foreach (var known in runs.Where(known => known.Reasons.Any(reason => reason.Delivery is not null))) // nobody is led to a list that is gone
        {
            var ids = known.Reasons.Select(reason => reason.Delivery).OfType<long>().ToList();
            var there = await db.Deliveries.Where(x => ids.Contains(x.Id)).Select(x => (long?)x.Id).ToListAsync(cancel);
            known.Reasons = [.. known.Reasons.Select(reason => reason.Delivery is null || there.Contains(reason.Delivery) ? reason : reason.WithoutDelivery())];
        }

        var shown = DeliveryResult.ShownOf(run, written);
        var places = written?.Input.Outputs.Index().ToDictionary(output => output.Item.Key, output => output.Index) ?? [];
        return new DeliveryResult(
            run,
            written,
            [.. files.Where(file => file.RunId == written?.Id).OrderBy(file => file.Kind).ThenBy(file => places.GetValueOrDefault(file.OutputKey ?? "", int.MaxValue))],
            files.Find(file => file.RunId == shown?.Id && file.Kind == OutputFileKind.HeldBack),
            one.State == DeliveryState.Calculating ? progress.Of(delivery) : null) { Gone = files.Where(file => !store.Has(delivery, file.StoredAs)).Select(file => file.Id).ToHashSet() };
    }

    /// <summary>A file that was written. The caller closes it.</summary>
    /// <exception cref="NotFoundException">There is no such file, or it was replaced by a newer one.</exception>
    public async Task<(string Name, Stream Content)> OpenAsync(Person actor, long delivery, long file, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var one = await db.Files.Where(x => x.Id == file && db.Deliveries.Any(owner => owner.Id == delivery && (owner.WrittenRunId == x.RunId || owner.RunId == x.RunId))).Select(x => new { x.FileName, x.StoredAs }).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        try
        {
            return (one.FileName, store.Open(delivery, one.StoredAs));
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new NotFoundException();
        }
    }

    /// <summary>All files that lie there. The caller closes them.</summary>
    /// <returns>The name of the price list, and the files in the order of the page. One that the disk does not have any more is not among them.</returns>
    /// <exception cref="NotFoundException">There is no such delivery, or no file.</exception>
    public async Task<(string List, IReadOnlyList<WrittenFile> Files)> OpenAllAsync(Person actor, long delivery, CancellationToken cancel = default)
    {
        var result = await GetAsync(actor, delivery, cancel);
        var list = await db.Deliveries.Where(x => x.Id == delivery).Select(x => x.FileName).SingleAsync(cancel);
        var files = new List<WrittenFile>();
        foreach (var file in result.Files.Where(file => !result.Gone.Contains(file.Id)))
        {
            files.Add(new WrittenFile(file.FileName, file.WrittenAt, store.Open(delivery, file.StoredAs)));
        }

        return files.Count > 0 ? (list, files) : throw new NotFoundException();
    }
}
