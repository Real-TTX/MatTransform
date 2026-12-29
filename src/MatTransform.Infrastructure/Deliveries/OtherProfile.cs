using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>Takes the profile away from a list again, so that somebody can choose another one, and goes back to what has gone out.</summary>
public sealed class OtherProfile(AppDbContext db, FileStore store, LogWriter log, Unlearning unlearning)
{
    /// <summary>What has gone out stays until something new does.</summary>
    public static bool IsPossible(DeliveryState state, bool hasProfile) => hasProfile && DeliveryStates.Calculable.Contains(state);

    /// <summary>The files are there, and beside them stands something else.</summary>
    /// <param name="isNewest">The files belong to the newest result.</param>
    public static bool CanKeep(DeliveryState state, bool isWritten, bool isNewest) => isWritten && (state is DeliveryState.Choosing or DeliveryState.Question or DeliveryState.Check or DeliveryState.Failed || (state == DeliveryState.Done && !isNewest));

    /// <summary>Takes the profile away from a list, because somebody has just said what it is instead. What it has taught the profile is forgotten, and what has gone out stays until something new does.</summary>
    /// <param name="delivery">Held by the caller, who gives it another profile in the same transaction.</param>
    /// <param name="profile">The one it has. Held for update.</param>
    /// <returns>Files that nobody needs any more; they are deleted behind the transaction, see <see cref="Drop"/>. And what is not forgotten.</returns>
    /// <exception cref="ConflictException">The delivery is being worked on.</exception>
    internal async Task<(IReadOnlyList<string> Files, LessonLeft? Left)> LeaveAsync(Person actor, Delivery delivery, SupplierProfile profile, CancellationToken cancel)
    {
        if (!IsPossible(delivery.State, delivery.ProfileId is not null))
        {
            throw new ConflictException();
        }

        var left = await unlearning.ForgetAsync(actor, delivery, profile, isWrong: true, cancel);
        (delivery.Reason, delivery.ProfileId, delivery.Supplier, delivery.RunId, delivery.Answers) = (null, null, null, delivery.WrittenRunId, []);
        log.AddProfile(LogAction.ProfileReleased, actor, delivery.Id, profile.Id, profile.Name);
        await db.SaveChangesAsync(cancel);
        await db.Drafts.Where(x => x.DeliveryId == delivery.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.DeliveryId, (long?)null).SetProperty(x => x.Wrong, (int?)null).SetProperty(x => x.Revision, x => x.Revision + 1), cancel); // what somebody has changed at the profile stays for its next list
        return (await ClearAsync(delivery, cancel), left);
    }

    internal void Drop(long delivery, IReadOnlyList<string> files) => store.Delete(delivery, files);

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
        var supplier = await db.Versions.Where(x => x.Id == written.VersionId).Select(x => (long?)x.ProfileId).SingleOrDefaultAsync(cancel);
        var profile = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {supplier} for update""").SingleOrDefaultAsync(cancel);
        (delivery.State, delivery.Reason, delivery.ProfileId, delivery.Supplier, delivery.RunId, delivery.Answers) = (DeliveryState.Done, null, profile?.Id, profile?.Name ?? written.Supplier ?? delivery.Supplier, delivery.WrittenRunId, []);
        log.Add(LogAction.OutputKept, Severity.Info, actor, id, delivery.FileName);
        await db.SaveChangesAsync(cancel);
        if (profile is not null)
        {
            await unlearning.RecallAsync(profile, await LastOutput.IdAsync(db, profile.Id, 0, cancel), cancel); // it may be the last one of this supplier again
            await db.SaveChangesAsync(cancel);
        }

        var files = await ClearAsync(delivery, cancel);
        await work.CommitAsync(CancellationToken.None);
        Drop(id, files);
    }

    /// <summary>Whatever does not belong to the files that have gone out is of no use any more.</summary>
    private async Task<IReadOnlyList<string>> ClearAsync(Delivery delivery, CancellationToken cancel)
    {
        var old = await db.Files.Where(x => x.RunId != delivery.WrittenRunId && db.Runs.Any(run => run.Id == x.RunId && run.DeliveryId == delivery.Id)).Select(x => x.StoredAs).ToListAsync(cancel);
        await db.Runs.Where(x => x.DeliveryId == delivery.Id && x.Id != delivery.WrittenRunId).ExecuteDeleteAsync(cancel);
        return old;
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
