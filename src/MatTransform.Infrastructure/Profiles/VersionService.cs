using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Bench;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Targets;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Profiles;

/// <summary>The versions of a profile: which there are, what is different, and going back to one.</summary>
public sealed class VersionService(AppDbContext db, VersionWriter versions)
{
    /// <exception cref="NotFoundException">There is no such profile.</exception>
    public async Task<(string Name, PageOf<VersionLine> Lines)> ListAsync(Person actor, long profile, int page, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var name = await db.Profiles.Where(x => x.Id == profile).Select(x => x.Name).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        var total = await db.Versions.CountAsync(x => x.ProfileId == profile, cancel);
        page = PageOf<VersionLine>.Nearest(page, Limits.VersionsAPage, total);
        return (name, new PageOf<VersionLine>(await NewestAsync(profile, (page - 1) * Limits.VersionsAPage, Limits.VersionsAPage, cancel), page, Limits.VersionsAPage, total));
    }

    internal async Task<IReadOnlyList<VersionLine>> NewestAsync(long profile, int skip, int most, CancellationToken cancel) =>
        await db.Versions.Where(x => x.ProfileId == profile).OrderByDescending(x => x.Number).Skip(skip).Take(most).Select(x => new VersionLine(x.Number, x.Title, x.AuthorName, x.CreateDate)).ToListAsync(cancel);

    /// <param name="number">The version that somebody looks at.</param>
    /// <param name="with">The one beside it. When nobody says anything that is the one that holds, and for that one the version before it.</param>
    /// <exception cref="NotFoundException">There is no such version.</exception>
    public async Task<VersionPair> CompareAsync(Person actor, long profile, int number, int? with, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var known = await db.Profiles.Where(x => x.Id == profile).Select(x => new { x.Name, Current = db.Versions.Where(version => version.Id == x.CurrentVersionId).Select(version => version.Number).Single() }).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        var other = with ?? (number == known.Current ? Math.Max(1, number - 1) : known.Current);
        var (older, newer) = (Math.Min(number, other), Math.Max(number, other));
        var two = await db.Versions.AsNoTracking().Where(x => x.ProfileId == profile && (x.Number == older || x.Number == newer)).ToDictionaryAsync(x => x.Number, cancel);
        var numbers = await db.Versions.Where(x => x.ProfileId == profile).OrderByDescending(x => x.Number).Select(x => x.Number).ToListAsync(cancel);
        return !two.ContainsKey(older) || !two.ContainsKey(newer) ? throw new NotFoundException() : new VersionPair(profile, known.Name, await SideAsync(two[older]), await SideAsync(two[newer]), known.Current, numbers);

        async Task<VersionSide> SideAsync(ProfileVersion version) => new(new VersionLine(version.Number, version.Title, version.AuthorName, version.CreateDate), version.Content, await WordsAsync(version.Content, cancel));
    }

    /// <summary>The version that holds beside what somebody has changed in the workbench and not saved yet.</summary>
    /// <exception cref="NotFoundException">There is no such draft, it is somebody else's, or it is one for a new supplier.</exception>
    public async Task<DraftPair> CompareDraftAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        var draft = await db.Drafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.AccountId == actor.Id && x.ProfileId != null, cancel) ?? throw new NotFoundException();
        var current = await db.Versions.AsNoTracking().SingleAsync(x => db.Profiles.Any(profile => profile.Id == draft.ProfileId && profile.CurrentVersionId == x.Id), cancel);
        return new DraftPair(id, draft.Name, new VersionSide(new VersionLine(current.Number, current.Title, current.AuthorName, current.CreateDate), current.Content, await WordsAsync(current.Content, cancel)), draft.Content, await WordsAsync(draft.Content, cancel));
    }

    /// <summary>What the parts of a version are called now.</summary>
    internal async Task<VersionWords> WordsAsync(ProfileContent content, CancellationToken cancel)
    {
        var target = await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Key == content.Target, cancel);
        var keys = ProfileCheck.RulesOf(content.Profile);
        var rules = await db.Rules.Where(x => keys.Contains(x.Key)).Select(x => new { x.Key, x.Name, x.Stage }).ToDictionaryAsync(x => x.Key, x => new RuleName(x.Name, x.Stage), cancel);
        var outputs = await db.Outputs.Where(x => content.Outputs.Contains(x.Key)).ToDictionaryAsync(x => x.Key, x => x.Name, cancel);
        return new VersionWords(target?.Fields ?? FieldList.Empty, rules, outputs, target?.Name);
    }

    /// <summary>What an old version does holds again. It becomes a new one, so nothing is lost.</summary>
    /// <param name="over">The version that holds as far as the person knows.</param>
    /// <returns>The number of the version that holds now.</returns>
    /// <exception cref="ConflictException">Somebody else has saved a newer version.</exception>
    /// <exception cref="RuleException">Its target is gone.</exception>
    public async Task<int> RestoreAsync(Person actor, long profile, int number, int over, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var held = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {profile} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        var back = await db.Versions.AsNoTracking().SingleOrDefaultAsync(x => x.ProfileId == profile && x.Number == number, cancel) ?? throw new NotFoundException();
        var current = await db.Versions.AsNoTracking().SingleAsync(x => x.Id == held.CurrentVersionId, cancel);
        if (current.Title is { Origin: VersionOrigin.Restored, Names: [var from] } && from == number.ToString(CultureInfo.InvariantCulture) && current.AccountId == actor.Id && current.Number == over + 1)
        {
            return current.Number; // a second click
        }

        if (current.Number != over)
        {
            throw new ConflictException();
        }

        if (VersionDiff.Between(current.Content, back.Content).Count == 0)
        {
            return current.Number;
        }

        var target = await db.Targets.Where(x => x.Key == back.Content.Target).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel) ?? throw new RuleException("Rule.VersionTarget");
        await TargetLock.HoldAsync(db, actor, target, cancel); // so nobody deletes it in the meantime
        held.TargetId = target;
        await versions.AddAsync(actor, held, back.Content, VersionTitle.Back(number), current.Number + 1, null, cancel);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return current.Number + 1;
    }
}
