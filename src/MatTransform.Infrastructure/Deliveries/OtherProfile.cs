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

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>Takes the profile away from a list again, so that somebody who chose the wrong supplier can choose another one.</summary>
public sealed class OtherProfile(AppDbContext db, FileStore store, LogWriter log)
{
    /// <summary>Only as long as nothing has gone out: afterwards the files belong to this supplier.</summary>
    public static bool IsPossible(DeliveryState state, bool hasProfile, bool isWritten) => hasProfile && !isWritten && state is DeliveryState.Check or DeliveryState.Failed;

    /// <exception cref="ConflictException">The delivery is being worked on, or its files have gone out.</exception>
    public async Task ReleaseAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Deliver);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.Deliver, cancel);
        if (delivery.State == DeliveryState.Choosing)
        {
            return; // a second click
        }

        if (!IsPossible(delivery.State, delivery.ProfileId is not null, delivery.WrittenRunId is not null))
        {
            throw new ConflictException();
        }

        var (profile, name) = (delivery.ProfileId!.Value, delivery.Supplier ?? "");
        (delivery.State, delivery.Reason, delivery.ProfileId, delivery.Supplier, delivery.RunId) = (DeliveryState.Choosing, null, null, null, null);
        log.AddProfile(LogAction.ProfileReleased, actor, id, profile, name);
        await db.SaveChangesAsync(cancel);
        await db.Drafts.Where(x => x.DeliveryId == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.DeliveryId, (long?)null).SetProperty(x => x.Wrong, (int?)null).SetProperty(x => x.Revision, x => x.Revision + 1), cancel); // what somebody has changed at the profile stays for its next list
        var old = await db.Files.Where(x => db.Runs.Any(run => run.Id == x.RunId && run.DeliveryId == id)).Select(x => x.StoredAs).ToListAsync(cancel);
        await db.Runs.Where(x => x.DeliveryId == id).ExecuteDeleteAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        store.Delete(id, old);
    }
}
