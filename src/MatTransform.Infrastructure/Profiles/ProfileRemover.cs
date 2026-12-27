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
using MatTransform.Infrastructure.Workbench;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Profiles;

/// <summary>Deletes a profile with its versions. Its deliveries stay, and what has gone out with them; the open ones need another profile.</summary>
/// <remarks>Whoever holds more than one thing takes them in this order: delivery, profile, target, draft.</remarks>
public sealed class ProfileRemover(AppDbContext db, FileStore store, Counter counter, LogWriter log)
{
    private const int Tries = 5;

    /// <returns>The name, for the note afterwards.</returns>
    /// <exception cref="NotFoundException">There is no such profile.</exception>
    /// <exception cref="RuleException">A list is being calculated with it.</exception>
    /// <exception cref="ConflictException">Lists of the supplier keep arriving.</exception>
    public async Task<string> DeleteAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        for (var trial = 0; trial < Tries; trial++)
        {
            if (await TryAsync(actor, id, cancel) is { } name)
            {
                return name;
            }

            db.ChangeTracker.Clear();
        }

        throw new ConflictException();
    }

    /// <returns>Nothing when a list has come to the profile while the others were taken. It must not be waited for with the profile in hand, so everything begins anew.</returns>
    private async Task<string?> TryAsync(Person actor, long id, CancellationToken cancel)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var lists = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "ProfileId" = {id} order by "Id" for update""").ToListAsync(cancel);
        var profile = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        if (await db.Deliveries.CountAsync(x => x.ProfileId == id, cancel) != lists.Count)
        {
            return null;
        }

        if (lists.Exists(delivery => delivery.State == DeliveryState.Calculating))
        {
            throw new RuleException("Rule.ProfileCalculating");
        }

        var open = lists.Where(delivery => DeliveryStates.Open.Contains(delivery.State)).ToList();
        foreach (var delivery in open)
        {
            (delivery.State, delivery.Reason, delivery.ProfileId, delivery.Supplier, delivery.RunId, delivery.Answers) = (DeliveryState.Choosing, null, null, null, delivery.WrittenRunId, []);
            log.AddProfile(LogAction.ProfileReleased, actor, delivery.Id, id, profile.Name);
        }

        foreach (var delivery in lists.Except(open))
        {
            (delivery.ProfileId, delivery.Supplier) = (null, delivery.State == DeliveryState.Reading ? null : profile.Name);
        }

        var drafts = await db.Drafts.Where(x => x.ProfileId == id).Select(x => x.Id).ToListAsync(cancel);
        log.AddProfile(LogAction.ProfileDeleted, actor, null, id, profile.Name);
        profile.CurrentVersionId = null;
        await db.SaveChangesAsync(cancel);

        var ids = open.Select(delivery => delivery.Id).ToList();
        var useless = db.Runs.Where(run => ids.Contains(run.DeliveryId) && !db.Deliveries.Any(delivery => delivery.WrittenRunId == run.Id));
        var files = await db.Files.Where(file => useless.Any(run => run.Id == file.RunId)).Join(db.Runs, file => file.RunId, run => run.Id, (file, run) => new { run.DeliveryId, file.StoredAs }).ToListAsync(cancel);
        await useless.ExecuteDeleteAsync(cancel);
        db.Profiles.Remove(profile);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        drafts.ForEach(counter.Forget);
        foreach (var of in files.ToLookup(file => file.DeliveryId, file => file.StoredAs))
        {
            store.Delete(of.Key, [.. of]);
        }

        return profile.Name;
    }
}
