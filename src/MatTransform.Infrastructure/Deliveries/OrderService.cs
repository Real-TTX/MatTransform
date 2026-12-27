using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What a person decides about a delivery: whose list it is, and that its files may go out. The job does the rest, see <see cref="RunHandler"/>.</summary>
public sealed class OrderService(AppDbContext db, JobQueue jobs, LogWriter log)
{
    /// <summary>Says by hand which supplier it is, and calculates the list.</summary>
    /// <exception cref="RuleException">There is no such profile any more.</exception>
    /// <exception cref="ConflictException">The delivery does not wait for that any more.</exception>
    public async Task ChooseAsync(Person actor, long id, long? profile, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await HoldAsync(actor, id, cancel);
        if (delivery.State is DeliveryState.Calculating or DeliveryState.Check && delivery.ProfileId is not null && delivery.ProfileId == profile)
        {
            return; // a second click
        }

        if (delivery.State != DeliveryState.Choosing)
        {
            throw new ConflictException();
        }

        var supplier = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {profile} for share""").AsNoTracking().SingleOrDefaultAsync(cancel) ?? throw new RuleException("Rule.ProfileMissing", "Profile");
        (delivery.State, delivery.ProfileId, delivery.Supplier) = (DeliveryState.Calculating, supplier.Id, supplier.Name);
        jobs.AddRun(id, RunOrder.Judge(actor.Language));
        log.AddProfile(LogAction.ProfileChosen, actor, id, supplier.Id, supplier.Name);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>Has the files written.</summary>
    /// <param name="run">The result that the person has seen.</param>
    /// <param name="outputs">The keys of the files they want.</param>
    /// <exception cref="RuleException">No file was chosen.</exception>
    /// <exception cref="ConflictException">There is another result by now, or it cannot go out.</exception>
    public async Task PutOutAsync(Person actor, long id, long run, IReadOnlyList<string> outputs, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(outputs);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await HoldAsync(actor, id, cancel);
        var result = await db.Runs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == delivery.RunId, cancel);
        var order = RunOrder.Write(actor, [.. outputs.Distinct()], result?.Seen ?? "", result?.VersionNumber ?? 0, run);
        if ((delivery.State == DeliveryState.Calculating ? await LastOrderAsync(id, cancel) : result?.Order) is { } known && known.IsSameAs(order))
        {
            return; // a second click, however late it comes
        }

        if (result?.Id != run || result is { IsBlocked: true } || delivery.State is not (DeliveryState.Check or DeliveryState.Done) || outputs.Any(key => result.Input.Outputs.All(output => output.Key != key)))
        {
            throw new ConflictException();
        }

        if (outputs.Count == 0)
        {
            throw new RuleException("Rule.OutputMissing", "Outputs");
        }

        delivery.State = DeliveryState.Calculating;
        jobs.AddRun(id, order);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    private async Task<RunOrder?> LastOrderAsync(long id, CancellationToken cancel)
    {
        var order = await db.Jobs.Where(x => x.Kind == RunHandler.Name && x.Subject == id && x.State != JobState.Failed).OrderByDescending(x => x.Id).Select(x => x.Payload).FirstOrDefaultAsync(cancel);
        return order is null ? null : EngineJson.Read<RunOrder>(order);
    }

    private async Task<Delivery> HoldAsync(Person actor, long id, CancellationToken cancel)
    {
        var delivery = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.Deliver, cancel);
        return delivery;
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Deliver);
    }
}
