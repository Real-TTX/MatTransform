using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Profiles;

/// <summary>The profiles that lists are calculated with. What they do is changed in the workbench; here is everything else.</summary>
/// <remarks>Whoever holds more than one thing takes them in this order: delivery, profile, target, draft.</remarks>
public sealed class ProfileService(AppDbContext db, DeliveryService deliveries, VersionService versions, VersionWriter writer, LogWriter log)
{
    private const int Newest = 5;

    public Task<int> CountAsync(Person actor, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return db.Profiles.CountAsync(cancel);
    }

    /// <param name="search">A part of the name of the supplier or of the target.</param>
    public async Task<PageOf<ProfileLine>> ListAsync(Person actor, string? search, int page, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var profiles = db.Profiles.Where(x => x.CurrentVersionId != null);
        if (SearchPattern.Of(search) is { } pattern)
        {
            profiles = profiles.Where(x => EF.Functions.ILike(x.Name, pattern, SearchPattern.Escape) || db.Targets.Any(target => target.Id == x.TargetId && EF.Functions.ILike(target.Name, pattern, SearchPattern.Escape)));
        }

        var total = await profiles.CountAsync(cancel);
        page = PageOf<ProfileLine>.Nearest(page, Limits.ProfilesAPage, total);
        var rows = await profiles.OrderBy(x => x.NameKey).Skip((page - 1) * Limits.ProfilesAPage).Take(Limits.ProfilesAPage).Select(x => new
        {
            x.Id,
            x.Name,
            Target = db.Targets.Where(target => target.Id == x.TargetId).Select(target => target.Name).Single(),
            Version = db.Versions.Where(version => version.Id == x.CurrentVersionId).Select(version => version.Number).Single(),
            Last = db.Deliveries.Join(db.Runs, one => one.WrittenRunId, run => run.Id, (_, run) => run).Where(run => db.Versions.Any(version => version.Id == run.VersionId && version.ProfileId == x.Id))
                .OrderByDescending(run => run.EndedAt).ThenByDescending(run => run.Id).Select(run => new { run.EndedAt, run.Good }).FirstOrDefault(),
            Open = db.Deliveries.Where(one => one.ProfileId == x.Id && DeliveryStates.Open.Contains(one.State)).OrderByDescending(one => one.Id).Select(one => new OpenList(one.Id, one.State)).FirstOrDefault(),
        }).ToListAsync(cancel);
        return new PageOf<ProfileLine>([.. rows.Select(x => new ProfileLine(x.Id, x.Name, x.Target, x.Version, x.Last?.EndedAt, x.Last?.Good, x.Open))], page, Limits.ProfilesAPage, total);
    }

    /// <returns>Nothing when there is no such profile.</returns>
    public Task<string?> NameAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return db.Profiles.Where(x => x.Id == id).Select(x => x.Name).SingleOrDefaultAsync(cancel);
    }

    /// <exception cref="NotFoundException">There is no such profile.</exception>
    public async Task<ProfileView> GetAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        var version = await db.Versions.AsNoTracking().SingleAsync(x => x.Id == profile.CurrentVersionId, cancel);
        var (open, waiting) = await deliveries.OpenOfAsync(id, cancel);
        var draft = await db.Drafts.AsNoTracking().SingleOrDefaultAsync(x => x.ProfileId == id && x.AccountId == actor.Id, cancel);
        var began = draft is null ? null : await db.Versions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == draft.BaseVersionId, cancel);
        var changes = draft is null ? 0 : VersionDiff.Between(began?.Content ?? version.Content, draft.Content).Count;
        return new ProfileView(id, profile.Name, profile.Description, version.Number, version.Content, await versions.WordsAsync(version.Content, cancel), await versions.NewestAsync(id, 0, Newest, cancel),
            await db.Versions.CountAsync(x => x.ProfileId == id, cancel), open, waiting, changes == 0 ? null : new OwnChanges(draft!.Id, draft.Revision, changes),
            await db.Deliveries.AnyAsync(x => x.ProfileId == id && DeliveryStates.Calculable.Contains(x.State), cancel), profile.SeenDetails())
        {
            Named = await NamedAsync(version.Content, await NamesAsync(id, profile.Name, cancel), cancel),
            CannotCompare = !version.Content.AlwaysAsk && await LastOutput.CannotCompareAsync(db, id, cancel),
        };
    }

    /// <summary>Changes the name and the description. Fields that hold the old name get the new one, and that is a new version, because other files come out.</summary>
    /// <param name="seen">What the form has carried along.</param>
    /// <exception cref="ConflictException">Somebody else has changed them.</exception>
    /// <exception cref="RuleException">The name is missing or taken.</exception>
    public async Task SaveDetailsAsync(Person actor, long id, string? name, string? description, string seen, CancellationToken cancel = default)
    {
        Check(actor);
        var text = Typed.Lines(description, Limits.Description, "Description");
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var profile = await HoldAsync(actor, id, cancel);
        if (profile.SeenDetails() != seen)
        {
            throw new ConflictException();
        }

        var (supplier, old) = (await ProfileLines.SupplierAsync(db, name, null, cancel, id), profile.Name);
        (profile.Name, profile.NameKey, profile.Description) = (supplier, NameKey.Of(supplier), text);
        if (db.ChangeTracker.HasChanges())
        {
            log.AddProfile(LogAction.ProfileChanged, actor, null, id, supplier);
        }

        await db.SaveSupplierAsync(cancel);
        if (supplier != old)
        {
            await RenameAsync(actor, profile, old, cancel);
        }

        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    private async Task RenameAsync(Person actor, SupplierProfile profile, string old, CancellationToken cancel)
    {
        var current = await db.Versions.AsNoTracking().SingleAsync(x => x.Id == profile.CurrentVersionId, cancel);
        var names = await NamesAsync(profile.Id, old, cancel);
        if (await NamedAsync(current.Content, names, cancel) is { Count: > 0 } fields)
        {
            var held = names.First(name => current.Content.Profile.Fields.Any(mapping => ProfileEdit.IsNamed(mapping, name)));
            await writer.AddAsync(actor, profile, Renamed(current.Content), VersionTitle.Renamed(fields, profile.Name, held), current.Number + 1, null, cancel);
        }

        var target = await db.Targets.FromSql($"""select * from "Target" where "Id" = {profile.TargetId} for update""").SingleAsync(cancel);
        if (target.Words.Rows.Any(row => row.LearnedFrom == old))
        {
            target.Words = new WordList([.. target.Words.Rows.Select(row => row.LearnedFrom == old ? row with { LearnedFrom = profile.Name } : row)]);
        }

        // what somebody is changing at the moment is not in the way of the new version
        foreach (var draft in await db.Drafts.FromSql($"""select * from "ProfileDraft" where "ProfileId" = {profile.Id} order by "Id" for update""").ToListAsync(cancel))
        {
            var content = Renamed(draft.Content);
            (draft.Name, draft.NameKey, draft.BaseVersionId) = (profile.Name, profile.NameKey, draft.BaseVersionId == current.Id ? profile.CurrentVersionId : draft.BaseVersionId);
            if (VersionDiff.Between(draft.Content, content).Count > 0)
            {
                draft.Content = content;
                draft.Revision++;
            }
        }

        ProfileContent Renamed(ProfileContent content) => names.Aggregate(content, (so, name) => ProfileEdit.Rename(so, name, profile.Name));
    }

    /// <summary>What the supplier is called in the files: its name, and in a copy still the one that it was made from.</summary>
    private async Task<IReadOnlyList<string>> NamesAsync(long profile, string name, CancellationToken cancel) =>
        await db.Versions.Where(x => x.ProfileId == profile && x.Number == 1).Select(x => x.Title).SingleOrDefaultAsync(cancel) is { Origin: VersionOrigin.Copied, Names: [var from] } && from != name ? [name, from] : [name];

    /// <returns>The names of the fields that hold one of these names.</returns>
    private async Task<IReadOnlyList<string>> NamedAsync(ProfileContent content, IReadOnlyList<string> names, CancellationToken cancel)
    {
        var ids = content.Profile.Fields.Where(mapping => names.Any(name => ProfileEdit.IsNamed(mapping, name))).Select(mapping => mapping.FieldId).ToList();
        var fields = ids.Count == 0 ? null : (await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Key == content.Target, cancel))?.Fields;
        return [.. ids.Select(id => fields?.Find(id)?.Field.Name).OfType<string>()];
    }

    /// <summary>
    /// Makes another profile that does the same. It does not know any columns yet: as long as nobody has put a list out with it, all lists belong to the one it was made from.
    /// </summary>
    /// <returns>The number of the new profile.</returns>
    public async Task<long> CopyAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var from = await HoldAsync(actor, id, cancel);
        var content = await db.Versions.Where(x => x.Id == from.CurrentVersionId).Select(x => x.Content).SingleAsync(cancel);
        var name = await FreeNameAsync(from.Name, actor.Language, cancel);
        var copy = db.Profiles.Add(new SupplierProfile { Name = name, NameKey = NameKey.Of(name), Description = from.Description, TargetId = from.TargetId }).Entity;
        await db.SaveSupplierAsync(cancel);
        await writer.AddAsync(actor, copy, content, VersionTitle.CopyOf(from.Name), 1, null, cancel);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return copy.Id;
    }

    /// <summary>"Falkner (copy)", and "Falkner (copy 2)" when there is one already.</summary>
    private async Task<string> FreeNameAsync(string name, string language, CancellationToken cancel)
    {
        for (var number = 1; ; number++)
        {
            var end = number == 1 ? TextCatalog.Get(language, "Profile.Copy") : TextCatalog.Get(language, "Profile.Copy.Many", number);
            try
            {
                return await ProfileLines.SupplierAsync(db, CleanText.Cut(name, Limits.Name - end.Length - 1) + " " + end, null, cancel);
            }
            catch (RuleException ex) when (ex.Key == "Rule.SupplierTaken")
            {
                // the next number
            }
        }
    }

    private async Task<SupplierProfile> HoldAsync(Person actor, long id, CancellationToken cancel)
    {
        var profile = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        return profile;
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
    }
}
