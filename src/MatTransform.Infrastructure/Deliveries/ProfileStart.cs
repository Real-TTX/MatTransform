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
using MatTransform.Infrastructure.Targets;
using MatTransform.Infrastructure.Workbench;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What becomes of a list whose rows are known and that has no profile yet.</summary>
public sealed class ProfileStart(AppDbContext db, LogWriter log)
{
    /// <returns>Nothing when the delivery does not wait for a profile any more.</returns>
    /// <exception cref="NotFoundException">There is no such delivery.</exception>
    public async Task<ProfileChoice?> GetAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Deliver);
        var one = await db.Deliveries.Where(x => x.Id == id).Select(x => new { x.State, x.FileName, x.Kind, x.Rows, x.ColumnCount }).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        var targets = await db.Targets.OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new TargetChoice(x.Key, x.Name)).ToListAsync(cancel);
        return one.State != DeliveryState.Choosing ? null
            : new ProfileChoice(id, one.FileName, one.Kind ?? FileKind.Delimited, one.Rows ?? 0, one.ColumnCount ?? 0, SupplierName.Of(one.FileName), targets);
    }

    /// <summary>Begins a profile for a new supplier. It starts with a column for every field where there is a reason for one.</summary>
    /// <param name="target">The key of the target.</param>
    /// <returns>The number of the draft.</returns>
    /// <exception cref="RuleException">The name is missing or taken.</exception>
    /// <exception cref="ConflictException">Somebody else has begun already.</exception>
    public async Task<long> BeginAsync(Person actor, long id, string? supplier, string? target, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Deliver);
        actor.Demand(Right.EditProfiles);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.Deliver, cancel);
        await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        if (delivery is not { State: DeliveryState.Choosing, Found: { } found })
        {
            throw new ConflictException();
        }

        var name = await WorkbenchService.SupplierAsync(db, supplier, null, cancel);
        var chosen = await db.Targets.Where(x => x.Key == target).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel) ?? throw new RuleException("Rule.TargetMissing", "Target");
        var into = await TargetLock.HoldAsync(db, actor, chosen, cancel); // so nobody deletes it in the meantime
        var outputs = await db.Outputs.Where(x => x.TargetId == into.Id).OrderBy(x => x.Place).Select(x => x.Key).ToListAsync(cancel);
        var profile = new Profile { Reading = Reading(delivery.Kind, found), Fields = FirstMapping.Of(found.Columns, into.Fields, into.Words, name) };
        var draft = db.Drafts.Add(new ProfileDraft { DeliveryId = id, AccountId = actor.Id, Name = name, NameKey = NameKey.Of(name), Content = ProfileCheck.Normalise(new ProfileContent(profile, into.Key, outputs)) }).Entity;
        delivery.State = DeliveryState.Drafting;
        log.Add(LogAction.ProfileBegun, Severity.Info, actor, id, name);
        await db.SaveSupplierAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return draft.Id;
    }

    /// <summary>How the files of a supplier are read as long as nobody says anything else. In JSON and XML another list could look better as soon as there are fewer articles.</summary>
    internal static ReadOptions Reading(FileKind? kind, FoundList? found) => kind is FileKind.Json or FileKind.Xml && found is not null ? new ReadOptions { List = found.List } : ReadOptions.Automatic;
}
