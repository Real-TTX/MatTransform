using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>Opens the profile of a supplier in the workbench. Everybody has a draft of their own there, so nobody sees half-finished changes of somebody else.</summary>
public sealed class DraftOpener(AppDbContext db, DraftStore drafts)
{
    /// <summary>Opens it with a list of the supplier. Changes that are not saved yet stay.</summary>
    /// <returns>The number of the draft.</returns>
    /// <exception cref="ConflictException">The delivery is being worked on, or has no profile any more.</exception>
    public async Task<long> OpenAsync(Person actor, long deliveryId, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {deliveryId} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        if (!DeliveryStates.Calculable.Contains(delivery.State) || delivery.ProfileId is not { } supplier)
        {
            throw new ConflictException();
        }

        var profile = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {supplier} for update""").SingleOrDefaultAsync(cancel) ?? throw new ConflictException();
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        var current = await db.Versions.AsNoTracking().SingleAsync(x => x.Id == profile.CurrentVersionId, cancel);
        var draft = await db.Drafts.FromSql($"""select * from "ProfileDraft" where "ProfileId" = {supplier} and "AccountId" = {actor.Id} for update""").SingleOrDefaultAsync(cancel);
        if (draft is null)
        {
            draft = db.Drafts.Add(new ProfileDraft { ProfileId = supplier, AccountId = actor.Id, Name = profile.Name, NameKey = profile.NameKey, BaseVersionId = current.Id, Content = current.Content }).Entity;
        }
        else if (draft.BaseVersionId != current.Id && !await HasChangesAsync(draft, cancel))
        {
            (draft.BaseVersionId, draft.Content, draft.Wrong) = (current.Id, current.Content, null);
            draft.Revision++;
        }

        if (draft.DeliveryId != deliveryId)
        {
            (draft.DeliveryId, draft.Wrong) = (deliveryId, null);
            draft.Revision++;
        }

        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return draft.Id;
    }

    /// <summary>Goes back to what is saved, also when somebody else has saved it.</summary>
    /// <returns>The number of the version that holds.</returns>
    public async Task<int> DiscardAsync(Person actor, long id, int revision, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        var number = 0;
        await drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var current = await db.Versions.AsNoTracking().SingleOrDefaultAsync(x => db.Profiles.Any(profile => profile.Id == draft.ProfileId && profile.CurrentVersionId == x.Id), cancel) ?? throw new NotFoundException();
            (draft.BaseVersionId, draft.Content, number) = (current.Id, current.Content, current.Number);
        }, cancel);
        return number;
    }

    private async Task<bool> HasChangesAsync(ProfileDraft draft, CancellationToken cancel) =>
        await db.Versions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == draft.BaseVersionId, cancel) is not { } before || VersionDiff.Between(before.Content, draft.Content).Count > 0;
}
