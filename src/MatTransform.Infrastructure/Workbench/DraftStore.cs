using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Reading;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Targets;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>A draft with what belongs to it.</summary>
/// <param name="File">Nothing when the delivery is gone.</param>
internal sealed record LoadedDraft(BenchDraft Draft, PreparedRun Run, KnownFile? File);

/// <summary>Reads drafts and writes them back, one change after the other.</summary>
public sealed class DraftStore(AppDbContext db, RunInputs inputs, ChangeMemory memory)
{
    /// <exception cref="NotFoundException">There is no such draft.</exception>
    internal async Task<LoadedDraft> LoadAsync(Person actor, long id, CancellationToken cancel) => await LoadAsync(await FindAsync(actor, id, cancel), cancel);

    /// <exception cref="NotFoundException">There is no such draft, or it is somebody else's.</exception>
    internal async Task<ProfileDraft> FindAsync(Person actor, long id, CancellationToken cancel) =>
        await db.Drafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) is { } draft && IsFor(draft, actor) ? draft : throw new NotFoundException();

    /// <summary>A profile for a new supplier belongs to all who may change profiles, the changes at a known one to whoever makes them.</summary>
    internal static bool IsFor(ProfileDraft draft, Person actor) => draft.ProfileId is null || draft.AccountId == actor.Id;

    /// <summary>The same with a profile that is not stored, to see what would become of it.</summary>
    internal async Task<LoadedDraft> LoadAsync(ProfileDraft draft, CancellationToken cancel)
    {
        var run = await inputs.BuildAsync(draft.Content, cancel);
        var file = await db.Deliveries.Where(x => x.Id == draft.DeliveryId).Select(x => new { x.Id, x.FileName, x.Kind, x.Size }).SingleOrDefaultAsync(cancel);
        return new LoadedDraft(new BenchDraft(draft.Id, draft.Revision, draft.Name, draft.Content, run.Target.Id, file?.Id, file?.FileName, await SavedAsync(draft, cancel)), run,
            file is null ? null : new KnownFile(file.Id, file.FileName, draft.Content.Profile.Reading.Kind ?? file.Kind ?? FileKind.Delimited, file.Size));
    }

    /// <summary>Changes a draft, unless somebody else was faster.</summary>
    /// <param name="revision">The one that the person has seen.</param>
    /// <param name="target">The target that the draft goes over to, or that something new belongs to. It has to stay until then, and it is always held before the draft.</param>
    /// <exception cref="ConflictException">It is another one by now.</exception>
    internal async Task ChangeAsync(Person actor, long id, int revision, Func<ProfileDraft, Task> change, CancellationToken cancel, long? target = null)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        if (target is { } next)
        {
            await TargetLock.HoldAsync(db, actor, next, cancel);
        }

        var draft = await db.Drafts.FromSql($"""select * from "ProfileDraft" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        if (!IsFor(draft, actor))
        {
            throw new NotFoundException();
        }

        if (draft.Revision != revision)
        {
            throw new ConflictException();
        }

        var before = draft.Content;
        await CatchUpAsync(draft, cancel);
        await change(draft);
        draft.Content = ProfileCheck.Normalise(draft.Content);
        if (db.ChangeTracker.HasChanges())
        {
            draft.Revision++;
            draft.Wrong = null;
        }

        await db.SaveSupplierAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        if (draft.Revision != revision)
        {
            memory.Keep(id, actor.Id, draft.Revision, before);
        }

        db.ChangeTracker.Clear();
    }

    /// <summary>Takes the last change back.</summary>
    /// <param name="revision">The one that the change has made.</param>
    /// <exception cref="ConflictException">Something else was changed since then.</exception>
    /// <exception cref="RuleException">Nobody knows any more how it was before.</exception>
    internal async Task UndoAsync(Person actor, long id, int revision, CancellationToken cancel)
    {
        if (memory.Before(id, actor.Id, revision) is not { } before)
        {
            throw (await FindAsync(actor, id, cancel)).Revision == revision ? new RuleException("Rule.UndoForgotten") : new ConflictException();
        }

        await ChangeAsync(actor, id, revision, draft =>
        {
            draft.Content = before.Target == draft.Content.Target ? before : throw new ConflictException(); // nobody holds the other target
            return Task.CompletedTask;
        }, cancel);
    }

    private async Task<BenchSaved?> SavedAsync(ProfileDraft draft, CancellationToken cancel)
    {
        if (draft.ProfileId is null)
        {
            return null;
        }

        var versions = await db.Versions.AsNoTracking().Where(x => x.Id == draft.BaseVersionId || db.Profiles.Any(profile => profile.Id == draft.ProfileId && profile.CurrentVersionId == x.Id)).OrderBy(x => x.Number).ToListAsync(cancel);
        var (began, current) = (versions[0], versions[^1]);
        var changes = VersionDiff.Between(began.Content, draft.Content).Count;
        return changes > 0 && began != current && VersionDiff.Between(current.Content, draft.Content).Count == 0
            ? new BenchSaved(draft.ProfileId.Value, current.Number, current.Number, current.AuthorName, 0, IsSame: true)
            : new BenchSaved(draft.ProfileId.Value, began.Number, current.Number, current.AuthorName, changes);
    }

    /// <summary>What somebody else has saved is what stands in the draft: from here on it goes on from that version, and nothing is in the way any more.</summary>
    private async Task CatchUpAsync(ProfileDraft draft, CancellationToken cancel)
    {
        if (draft.ProfileId is not null && await db.Versions.AsNoTracking().SingleAsync(x => db.Profiles.Any(profile => profile.Id == draft.ProfileId && profile.CurrentVersionId == x.Id), cancel) is var current
            && draft.BaseVersionId != current.Id && VersionDiff.Between(current.Content, draft.Content).Count == 0)
        {
            draft.BaseVersionId = current.Id;
        }
    }
}
