using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>Takes the profile away from a list again, so that somebody can choose another one, and goes back to what has gone out.</summary>
public sealed class OtherProfile(AppDbContext db, FileStore store, LogWriter log)
{
    /// <summary>What has gone out stays until something new does.</summary>
    public static bool IsPossible(DeliveryState state, bool hasProfile) => hasProfile && DeliveryStates.Calculable.Contains(state);

    /// <summary>The files are there, and beside them stands something else.</summary>
    /// <param name="isNewest">The files belong to the newest result.</param>
    public static bool CanKeep(DeliveryState state, bool isWritten, bool isNewest) => isWritten && (state is DeliveryState.Choosing or DeliveryState.Question or DeliveryState.Check or DeliveryState.Failed || (state == DeliveryState.Done && !isNewest));

    /// <exception cref="ConflictException">The delivery is being worked on.</exception>
    public async Task ReleaseAsync(Person actor, long id, CancellationToken cancel = default)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await HoldAsync(actor, id, cancel);
        if (delivery.State == DeliveryState.Choosing)
        {
            return; // a second click
        }

        if (!IsPossible(delivery.State, delivery.ProfileId is not null))
        {
            throw new ConflictException();
        }

        var (profile, name) = (delivery.ProfileId!.Value, delivery.Supplier ?? "");
        (delivery.State, delivery.Reason, delivery.ProfileId, delivery.Supplier, delivery.RunId, delivery.Answers) = (DeliveryState.Choosing, null, null, null, delivery.WrittenRunId, []);
        log.AddProfile(LogAction.ProfileReleased, actor, id, profile, name);
        await db.SaveChangesAsync(cancel);
        await db.Drafts.Where(x => x.DeliveryId == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.DeliveryId, (long?)null).SetProperty(x => x.Wrong, (int?)null).SetProperty(x => x.Revision, x => x.Revision + 1), cancel); // what somebody has changed at the profile stays for its next list
        await FinishAsync(work, delivery, cancel);
    }

    /// <summary>The files that have gone out are right after all: whatever stands beside them goes, and the list belongs to the supplier again that they were made for.</summary>
    /// <exception cref="ConflictException">There is nothing to go back to any more.</exception>
    public async Task KeepWrittenAsync(Person actor, long id, CancellationToken cancel = default)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await HoldAsync(actor, id, cancel);
        if (delivery.State == DeliveryState.Done && delivery.RunId == delivery.WrittenRunId)
        {
            return; // a second click
        }

        if (!CanKeep(delivery.State, delivery.WrittenRunId is not null, delivery.RunId == delivery.WrittenRunId))
        {
            throw new ConflictException();
        }

        var written = await db.Runs.Where(x => x.Id == delivery.WrittenRunId).Select(x => new { x.Supplier, x.VersionId }).SingleAsync(cancel);
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(x => db.Versions.Any(version => version.Id == written.VersionId && version.ProfileId == x.Id), cancel);
        (delivery.State, delivery.Reason, delivery.ProfileId, delivery.Supplier, delivery.RunId, delivery.Answers) = (DeliveryState.Done, null, profile?.Id, profile?.Name ?? written.Supplier ?? delivery.Supplier, delivery.WrittenRunId, []);
        log.Add(LogAction.OutputKept, Severity.Info, actor, id, delivery.FileName);
        await db.SaveChangesAsync(cancel);
        await FinishAsync(work, delivery, cancel);
    }

    /// <summary>Whatever does not belong to the files that have gone out is of no use any more.</summary>
    private async Task FinishAsync(IDbContextTransaction work, Delivery delivery, CancellationToken cancel)
    {
        var old = await db.Files.Where(x => x.RunId != delivery.WrittenRunId && db.Runs.Any(run => run.Id == x.RunId && run.DeliveryId == delivery.Id)).Select(x => x.StoredAs).ToListAsync(cancel);
        await db.Runs.Where(x => x.DeliveryId == delivery.Id && x.Id != delivery.WrittenRunId).ExecuteDeleteAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        store.Delete(delivery.Id, old);
    }

    private async Task<Delivery> HoldAsync(Person actor, long id, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Deliver);
        var delivery = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.Deliver, cancel);
        return delivery;
    }
}
