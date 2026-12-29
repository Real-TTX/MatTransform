using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Targets;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What becomes of a list whose rows are known and that has no profile yet.</summary>
public sealed class ProfileStart(AppDbContext db, LogWriter log, OtherProfile others)
{
    /// <returns>Nothing when no profile can be chosen for it at this moment.</returns>
    /// <exception cref="NotFoundException">There is no such delivery.</exception>
    public async Task<ProfileChoice?> GetAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Deliver);
        var one = await db.Deliveries.Where(x => x.Id == id).Select(x => new { x.State, x.FileName, x.Kind, x.Rows, x.ColumnCount, x.Found, x.ProfileId }).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        if (one.State != DeliveryState.Choosing && !OtherProfile.IsPossible(one.State, one.ProfileId is not null))
        {
            return null;
        }

        var profiles = await MatchesAsync(one.FileName, one.Found, one.ProfileId, cancel);
        var targets = await db.Targets.OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new TargetChoice(x.Key, x.Name)).ToListAsync(cancel);
        return new ProfileChoice(id, one.FileName, one.Kind ?? FileKind.Delimited, one.Rows ?? 0, one.ColumnCount ?? 0, SupplierName.Of(one.FileName), targets, profiles) { Others = one.Found?.Others, HasProfile = one.ProfileId is not null };
    }

    /// <summary>All profiles but the one it has, the ones that know this list best first. One with which nothing has gone out yet, like a copy for another target, knows the columns that it uses.</summary>
    private async Task<IReadOnlyList<ProfileMatch>> MatchesAsync(string fileName, FoundList? found, long? own, CancellationToken cancel)
    {
        var columns = (found?.Columns ?? []).Select(column => column.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stem = SupplierFile.StemOf(fileName);
        var profiles = await db.Profiles.Where(x => x.Id != own).OrderBy(x => x.NameKey).Select(x => new { x.Id, x.Name, x.KnownColumns, x.FileStem, x.CurrentVersionId }).ToListAsync(cancel);
        var newest = profiles.Where(one => one.KnownColumns.Count == 0).Select(one => one.CurrentVersionId).ToList();
        var used = (await db.Versions.AsNoTracking().Where(x => newest.Contains(x.Id)).ToListAsync(cancel)).ToDictionary(x => x.ProfileId, x => (IReadOnlyList<string>)[.. x.Content.Profile.Fields.Select(field => field.Column).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)]);
        return [.. profiles.Select(one =>
        {
            var (there, all) = SupplierFile.Match(used.GetValueOrDefault(one.Id) ?? one.KnownColumns, columns);
            return new ProfileMatch(one.Id, one.Name, there, all, stem is not null && one.FileStem == stem);
        }).OrderByDescending(one => one.Share).ThenByDescending(one => one.IsNamed)];
    }

    /// <summary>Who has the name of a supplier already.</summary>
    /// <returns>The draft of a new profile, or a profile, or neither.</returns>
    public async Task<(long? Draft, long? Profile)> FindAsync(Person actor, string? supplier, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
        var key = NameKey.Of(supplier?.Trim() ?? "");
        return (await db.Drafts.Where(x => x.ProfileId == null && x.NameKey == key).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel), await db.Profiles.Where(x => x.NameKey == key).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel));
    }

    /// <summary>Begins a profile for a new supplier. It starts with a column for every field where there is a reason for one.</summary>
    /// <param name="target">The key of the target.</param>
    /// <returns>The number of the draft, and what the list has taught another supplier and nobody has taken back.</returns>
    /// <exception cref="RuleException">The name is missing or taken.</exception>
    /// <exception cref="ConflictException">Somebody else has begun already.</exception>
    public async Task<(long Draft, LessonLeft? Left)> BeginAsync(Person actor, long id, string? supplier, string? target, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Deliver);
        actor.Demand(Right.EditProfiles);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.Deliver, cancel);
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        if (delivery.Found is not { } found || (delivery.State != DeliveryState.Choosing && !OtherProfile.IsPossible(delivery.State, delivery.ProfileId is not null)))
        {
            throw new ConflictException();
        }

        var old = delivery.ProfileId is { } has ? await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {has} for update""").SingleAsync(cancel) : null;
        var (files, left) = old is null ? ([], null) : await others.LeaveAsync(actor, delivery, old, cancel);

        var name = await ProfileLines.SupplierAsync(db, supplier, null, cancel);
        var chosen = await db.Targets.Where(x => x.Key == target).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel) ?? throw new RuleException("Rule.TargetMissing", "Target");
        var into = await TargetLock.HoldAsync(db, actor, chosen, cancel); // so nobody deletes it in the meantime
        var outputs = await db.Outputs.Where(x => x.TargetId == into.Id).OrderBy(x => x.Place).Select(x => x.Key).ToListAsync(cancel);
        var profile = new Profile { Reading = Reading(delivery.Kind, found), Fields = FirstMapping.Of(found.Columns, into.Fields, into.Words, name) };
        var draft = db.Drafts.Add(new ProfileDraft { DeliveryId = id, AccountId = actor.Id, Name = name, NameKey = NameKey.Of(name), Content = ProfileCheck.Normalise(new ProfileContent(profile, into.Key, outputs)) }).Entity;
        delivery.State = DeliveryState.Drafting;
        log.Add(LogAction.ProfileBegun, Severity.Info, actor, id, name);
        await db.SaveSupplierAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        others.Drop(id, files);
        return (draft.Id, left);
    }

    /// <summary>How the files of a supplier are read as long as nobody says anything else. In JSON and XML another list could look better as soon as there are fewer articles.</summary>
    internal static ReadOptions Reading(FileKind? kind, FoundList? found) => kind is FileKind.Json or FileKind.Xml && found is not null ? new ReadOptions { List = found.List } : ReadOptions.Automatic;
}
