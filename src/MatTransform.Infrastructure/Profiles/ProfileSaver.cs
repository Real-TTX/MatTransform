using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Targets;
using MatTransform.Infrastructure.Workbench;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Profiles;

/// <summary>What somebody wants who saves a profile.</summary>
/// <param name="Revision">The state of the draft that the page shows.</param>
/// <param name="PutOut">The files are to be written with it at once.</param>
/// <param name="Seen">What the page has shown, see <see cref="RunInput.Seen"/>. Only for the files.</param>
/// <param name="Over">The version of somebody else that the person has been told about and wants to save over.</param>
public sealed record SaveOrder(int Revision, bool PutOut = false, string? Seen = null, int? Over = null);

/// <param name="Delivery">Where it goes on; nothing when the list is gone.</param>
/// <param name="Number">The version that holds now.</param>
/// <param name="IsNew">Nothing had changed otherwise, and the old one is still right.</param>
public sealed record SavedProfile(long Profile, long? Delivery, int Number, bool IsNew);

/// <summary>Turns a draft into the next version of a profile, and sends its list on. Everything happens at once or not at all.</summary>
/// <remarks>Whoever holds more than one thing takes them in this order: delivery, profile, target, draft.</remarks>
public sealed class ProfileSaver(AppDbContext db, RunInputs inputs, JobQueue jobs, LogWriter log, Counter counter, TimeProvider clock)
{
    /// <exception cref="NotFoundException">There is no such draft.</exception>
    /// <exception cref="ConflictException">Somebody else has changed the draft or saved a newer version, or the result is not the one the person has seen.</exception>
    /// <exception cref="RuleException">The supplier is taken, or nothing can go out.</exception>
    public async Task<SavedProfile> SaveAsync(Person actor, long id, SaveOrder order, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(order);
        actor.Demand(Right.EditProfiles);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        if (await db.Drafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) is not { } known || !DraftStore.IsFor(known, actor))
        {
            return await SavedBeforeAsync(actor, id, cancel);
        }

        var delivery = known.DeliveryId is { } list ? await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {list} for update""").SingleOrDefaultAsync(cancel) : null;
        var profile = known.ProfileId is { } supplier ? await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {supplier} for update""").SingleOrDefaultAsync(cancel) : null;
        var targetId = await db.Targets.Where(x => x.Key == known.Content.Target).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        var target = await TargetLock.HoldAsync(db, actor, targetId, cancel);
        if (await db.Drafts.FromSql($"""select * from "ProfileDraft" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) is not { } draft)
        {
            return await SavedBeforeAsync(actor, id, cancel); // by a second click, while this one was waiting
        }

        if (draft.Revision != order.Revision || draft.DeliveryId != delivery?.Id || draft.ProfileId != profile?.Id || draft.Content.Target != target.Key)
        {
            throw new ConflictException();
        }

        if (delivery is not null && DeliveryStates.Busy.Contains(delivery.State))
        {
            throw new RuleException("Rule.StillCalculating");
        }

        if ((await inputs.BuildAsync(draft.Content, cancel)).Input.IsIdle())
        {
            throw new RuleException("Rule.IdleRule"); // it would look as if it did something, for every list to come
        }

        var (number, isNew) = profile is null ? (0, true) : await ChangedAsync(profile, draft, order, cancel);
        profile ??= await AddProfileAsync(draft, target, cancel);
        if (isNew)
        {
            number++;
            await AddVersionAsync(actor, profile, draft, target, number, cancel);
            await CalculateAgainAsync(actor, profile, number, delivery, cancel);
        }

        db.Drafts.Remove(draft);
        if (delivery is not null)
        {
            await SendOnAsync(actor, delivery, profile, draft, order, number, isNew, cancel);
        }

        await db.SaveSupplierAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        counter.Forget(id);
        return new SavedProfile(profile.Id, delivery?.Id, number, isNew);
    }

    /// <summary>The draft is a version already: somebody has clicked twice, or comes back to an old page.</summary>
    private async Task<SavedProfile> SavedBeforeAsync(Person actor, long id, CancellationToken cancel) => await FindSavedAsync(actor, id, cancel) ?? throw new NotFoundException();

    /// <summary>What has become of a draft that is not there any more.</summary>
    /// <returns>Nothing when it was never saved.</returns>
    public Task<SavedProfile?> FindSavedAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        return db.Versions.Where(x => x.DraftId == id).OrderByDescending(x => x.Id).Select(x => new SavedProfile(x.ProfileId, x.DeliveryId, x.Number, false)).FirstOrDefaultAsync(cancel);
    }

    private async Task<(int Number, bool IsNew)> ChangedAsync(SupplierProfile profile, ProfileDraft draft, SaveOrder order, CancellationToken cancel)
    {
        var current = await db.Versions.AsNoTracking().SingleAsync(x => x.Id == profile.CurrentVersionId, cancel);
        var changes = VersionDiff.Between(current.Content, draft.Content);
        return changes.Count > 0 && draft.BaseVersionId != current.Id && order.Over != current.Number ? throw new ConflictException() : (current.Number, changes.Count > 0);
    }

    private async Task<SupplierProfile> AddProfileAsync(ProfileDraft draft, Target target, CancellationToken cancel)
    {
        var name = await ProfileLines.SupplierAsync(db, draft.Name, draft.Id, cancel);
        var found = await db.Deliveries.Where(x => x.Id == draft.DeliveryId).Select(x => new { x.FileName, x.Found }).SingleOrDefaultAsync(cancel);
        var profile = db.Profiles.Add(new SupplierProfile
        {
            Name = name,
            NameKey = NameKey.Of(name),
            TargetId = target.Id,
            KnownColumns = [.. found?.Found?.Columns.Select(column => column.Name) ?? []],
            FileStem = found is null ? null : SupplierFile.StemOf(found.FileName),
        }).Entity;
        await db.SaveSupplierAsync(cancel);
        return profile;
    }

    private async Task AddVersionAsync(Person actor, SupplierProfile profile, ProfileDraft draft, Target target, int number, CancellationToken cancel)
    {
        var before = await db.Versions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == profile.CurrentVersionId, cancel);
        var title = before is null ? VersionTitle.First : VersionTitle.Of(VersionDiff.Between(before.Content, draft.Content), target.Fields);
        var version = db.Versions.Add(new ProfileVersion
        {
            ProfileId = profile.Id,
            Number = number,
            Content = draft.Content with { Touched = [.. draft.Content.Profile.Fields.Select(field => field.FieldId)] }, // whoever saves a proposal has decided for it
            Title = title,
            DraftId = draft.Id,
            DeliveryId = draft.DeliveryId,
            AccountId = actor.Id,
            AuthorName = actor.Name,
            CreateDate = clock.GetUtcNow().UtcDateTime,
        }).Entity;
        await db.SaveChangesAsync(cancel);
        (profile.CurrentVersionId, profile.TargetId) = (version.Id, target.Id);
        log.AddProfile(LogAction.ProfileSaved, actor, draft.DeliveryId, profile.Id, profile.Name, number.ToString(CultureInfo.InvariantCulture), EngineJson.Write(title));
    }

    /// <summary>
    /// Other lists of the supplier that wait show what the old version made of them, and one that could not go out again may be possible now. One that somebody holds at this moment is left
    /// out: its own job sees the new version.
    /// </summary>
    private async Task CalculateAgainAsync(Person actor, SupplierProfile profile, int number, Delivery? own, CancellationToken cancel)
    {
        var waiting = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "ProfileId" = {profile.Id} and ("State" = {DeliveryState.Check} or "State" = {DeliveryState.Done} and "RunId" <> "WrittenRunId") order by "Id" for update skip locked""").ToListAsync(cancel);
        foreach (var delivery in waiting.Where(delivery => delivery.Id != own?.Id))
        {
            delivery.State = DeliveryState.Calculating;
            jobs.AddRun(delivery.Id, RunOrder.Judge(actor.Language, number - 1));
        }
    }

    /// <summary>The list is calculated with what holds from now on. When nothing is new and nothing is to go out it stays as it is.</summary>
    private async Task SendOnAsync(Person actor, Delivery delivery, SupplierProfile profile, ProfileDraft draft, SaveOrder order, int number, bool isNew, CancellationToken cancel)
    {
        if (!order.PutOut && !isNew && delivery.ProfileId == profile.Id)
        {
            return;
        }

        var write = RunOrder.Judge(actor.Language, number);
        if (order.PutOut)
        {
            var input = (await inputs.BuildAsync(draft.Content, cancel)).Input;
            write = input.Outputs.Count == 0 ? throw new RuleException("Rule.OutputMissing")
                : input.Seen() != order.Seen ? throw new ConflictException()
                : RunOrder.Write(actor, [.. input.Outputs.Select(output => output.Key)], order.Seen, number);
        }

        (delivery.State, delivery.Reason, delivery.ProfileId, delivery.Supplier) = (DeliveryState.Calculating, null, profile.Id, profile.Name);
        jobs.AddRun(delivery.Id, write);
    }
}
