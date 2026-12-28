using MatTransform.Core.Backup;
using MatTransform.Core.Profiles;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Backup;

/// <summary>Reads what people have set up, in the form in which a backup holds it.</summary>
public sealed class InstallationReader(AppDbContext db, TimeProvider clock)
{
    /// <summary>Everything apart from the profiles.</summary>
    internal async Task<BackupContent> HeadAsync(CancellationToken cancel)
    {
        var outputs = (await db.Outputs.AsNoTracking().OrderBy(x => x.Place).ThenBy(x => x.Id).ToListAsync(cancel)).ToLookup(output => output.TargetId, output => new BackupOutput(output.Key, output.Name, output.Content, output.Description));
        var targets = await db.Targets.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancel);
        var rules = await db.Rules.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancel);
        var keep = await db.Settings.Select(x => x.KeepDeliveries).SingleAsync(cancel);
        var keys = targets.ToDictionary(target => target.Id, target => target.Key);
        return new BackupContent(BackupKind.Backup, clock.GetUtcNow().UtcDateTime,
            [.. targets.Select(target => new BackupTarget(target.Key, target.Name, target.TechnicalName, target.Fields, target.Words.WithoutDeliveries(), [.. outputs[target.Id]], target.Description))],
            [.. rules.Select(rule => new BackupRule(rule.Key, rule.Name, rule.Stage, rule.Content, rule.TargetId is { } target ? keys[target] : null, rule.Description, rule.TestValues))],
            [], new BackupSettings(keep));
    }

    /// <summary>Everything, each profile with its current version only.</summary>
    internal async Task<BackupContent> NowAsync(CancellationToken cancel)
    {
        var profiles = await db.Profiles.Join(db.Versions, profile => profile.CurrentVersionId, version => version.Id, (profile, version) => new { profile, version }).AsNoTracking().OrderBy(x => x.profile.Id).ToListAsync(cancel);
        return await HeadAsync(cancel) with { Profiles = [.. profiles.Select(one => Of(one.profile, [one.version]))] };
    }

    /// <summary>The suppliers for whom somebody is making a profile at the moment.</summary>
    internal Task<List<string>> BegunAsync(CancellationToken cancel) => db.Drafts.Where(x => x.ProfileId == null).Select(x => x.Name).ToListAsync(cancel);

    /// <summary>The numbers of all profiles, those that were made first in front.</summary>
    internal Task<List<long>> ProfilesAsync(CancellationToken cancel) => db.Profiles.Where(x => x.CurrentVersionId != null).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(cancel);

    internal async Task<BackupProfile> ProfileAsync(long id, int versions, CancellationToken cancel)
    {
        var profile = await db.Profiles.AsNoTracking().SingleAsync(x => x.Id == id, cancel);
        var newest = await db.Versions.AsNoTracking().Where(x => x.ProfileId == id).OrderByDescending(x => x.Number).Take(versions).ToListAsync(cancel);
        newest.Reverse();
        return Of(profile, newest);
    }

    /// <summary>A version from later than now was made while the clock of the server was wrong. Nobody would take a backup that says so.</summary>
    private BackupProfile Of(SupplierProfile profile, IEnumerable<ProfileVersion> versions) => new(profile.Key, profile.Name,
        [.. versions.Select(version => new BackupVersion(version.Number, version.Content, version.Title, version.CreateDate < clock.GetUtcNow().UtcDateTime ? version.CreateDate : clock.GetUtcNow().UtcDateTime))], profile.KnownColumns, profile.FileStem, profile.Description);
}
