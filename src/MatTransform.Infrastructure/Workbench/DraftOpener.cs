using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Workbench;

/// <param name="IsAsking">Nothing was opened yet: there are changes from another list.</param>
/// <param name="From">The name of that list; nothing when it is gone.</param>
public sealed record OpenedDraft(long Id, bool IsAsking = false, string? From = null);

/// <summary>Opens the profile of a supplier in the workbench. Everybody has a draft of their own there, so nobody sees half-finished changes of somebody else.</summary>
public sealed class DraftOpener(AppDbContext db, DraftStore drafts, RunInputs inputs)
{
    /// <summary>Opens it with a list of the supplier. When there are changes from another list that are not saved yet, the person has to say what becomes of them.</summary>
    /// <param name="keep">Whether these changes stay. Nothing as long as nobody was asked.</param>
    /// <exception cref="ConflictException">The delivery is being worked on, or has no profile any more.</exception>
    public async Task<OpenedDraft> OpenAsync(Person actor, long deliveryId, bool? keep = null, CancellationToken cancel = default)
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
        else
        {
            var hasChanges = await HasChangesAsync(draft, cancel);
            if (hasChanges && keep is null && draft.DeliveryId != deliveryId)
            {
                return new OpenedDraft(draft.Id, IsAsking: true, await db.Deliveries.Where(x => x.Id == draft.DeliveryId).Select(x => x.FileName).SingleOrDefaultAsync(cancel));
            }

            if (hasChanges ? keep == false : draft.BaseVersionId != current.Id)
            {
                (draft.BaseVersionId, draft.Content, draft.Wrong) = (current.Id, current.Content, null);
                draft.Revision++;
            }
        }

        if (await AnsweredAsync(draft.Content, delivery, cancel) is { } answered)
        {
            (draft.Content, draft.Wrong) = (answered, null);
            draft.Revision++;
        }

        if (draft.DeliveryId != deliveryId)
        {
            (draft.DeliveryId, draft.Wrong) = (deliveryId, null);
            draft.Revision++;
        }

        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return new OpenedDraft(draft.Id);
    }

    /// <summary>What somebody has said about missing columns of the list is not asked again in the workbench. A field that was to stay empty for once is not emptied for ever, so there it is asked.</summary>
    /// <returns>Nothing when the answers change nothing.</returns>
    private async Task<ProfileContent?> AnsweredAsync(ProfileContent content, Delivery delivery, CancellationToken cancel)
    {
        var answers = delivery.Answers.Where(answer => answer.NewColumn is not null).ToList();
        var after = answers.Count == 0 ? content : ColumnAnswers.Apply(content, answers, (await inputs.BuildAsync(content, cancel)).Named);
        return VersionDiff.Between(content, after).Count == 0 ? null : after;
    }

    /// <summary>Opens the profile with the list that somebody has worked on last, or else with the newest one. Changes that are not saved yet stay.</summary>
    /// <exception cref="RuleException">There is no list to open it with.</exception>
    public async Task<OpenedDraft> OpenProfileAsync(Person actor, long profile, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        var list = await db.Deliveries.Where(x => x.ProfileId == profile && DeliveryStates.Calculable.Contains(x.State))
            .OrderByDescending(x => db.Drafts.Any(draft => draft.ProfileId == profile && draft.AccountId == actor.Id && draft.DeliveryId == x.Id)).ThenByDescending(x => x.Id).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancel);
        return await OpenAsync(actor, list ?? throw new RuleException("Rule.ProfileFile"), keep: true, cancel);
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
