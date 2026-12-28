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

/// <summary>Why a result is not the newest any more.</summary>
/// <param name="IsProfile">The profile, its target or a rule. Otherwise it is only the program.</param>
/// <param name="Version">The version it was calculated with.</param>
/// <param name="Seen">See <see cref="RunInput.Seen"/>.</param>
public sealed record ChangedSince(bool IsProfile, int Version, string Seen);

/// <summary>What a person decides about a delivery: whose list it is, and that its files may go out. The job does the rest, see <see cref="RunHandler"/>.</summary>
public sealed class OrderService(AppDbContext db, RunInputs inputs, JobQueue jobs, LogWriter log, OtherProfile others)
{
    /// <summary>Says by hand which supplier it is, and calculates the list. When it belongs to another one until now, it leaves that one.</summary>
    /// <returns>What it has taught that one and nobody has taken back.</returns>
    /// <exception cref="RuleException">There is no such profile any more.</exception>
    /// <exception cref="ConflictException">The delivery does not wait for that any more.</exception>
    public async Task<LessonLeft?> ChooseAsync(Person actor, long id, long? profile, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await HoldAsync(actor, id, cancel);
        if (delivery.ProfileId is not null && delivery.ProfileId == profile)
        {
            return null; // a second click
        }

        if (delivery.State != DeliveryState.Choosing && !OtherProfile.IsPossible(delivery.State, delivery.ProfileId is not null))
        {
            throw new ConflictException();
        }

        // both at once and in one order, so that two people who change two lists the other way round do not wait for each other
        var both = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {profile} or "Id" = {delivery.ProfileId} order by "Id" for update""").ToListAsync(cancel);
        var supplier = both.Find(one => one.Id == profile) ?? throw new RuleException("Rule.ProfileMissing", "Profile");
        var (files, left) = delivery.ProfileId is null ? ([], null) : await others.LeaveAsync(actor, delivery, both.Single(one => one.Id == delivery.ProfileId), cancel);
        (delivery.State, delivery.ProfileId, delivery.Supplier) = (DeliveryState.Calculating, supplier.Id, supplier.Name);
        jobs.AddRun(id, RunOrder.Judge(actor.Language) with { Because = CheckCode.ChosenByHand });
        log.AddProfile(LogAction.ProfileChosen, actor, id, supplier.Id, supplier.Name);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        others.Drop(id, files);
        return left;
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

        if (result?.Id != run || result is { IsBlocked: true } || delivery.State is not (DeliveryState.Check or DeliveryState.Done) || delivery.ProfileId is null || outputs.Any(key => result.Input.Outputs.All(output => output.Key != key)))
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

    /// <summary>Calculates the list with what holds now. The files that have gone out stay beside the new result until somebody puts that out.</summary>
    /// <param name="run">The result that the person has seen.</param>
    /// <exception cref="ConflictException">There is another result by now, or nothing has changed.</exception>
    public async Task CalculateAgainAsync(Person actor, long id, long run, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await HoldAsync(actor, id, cancel);
        if (delivery.State == DeliveryState.Calculating && await LastOrderAsync(id, cancel) is { Mode: RunMode.Judge } known && known.Run == run)
        {
            return; // a second click
        }

        if (delivery.RunId != run || await ChangedSinceAsync(delivery, cancel) is not { } changed)
        {
            throw new ConflictException();
        }

        delivery.State = DeliveryState.Calculating;
        jobs.AddRun(id, RunOrder.Judge(actor.Language) with { Run = run, Version = changed.Version, Seen = changed.Seen });
        log.AddProfile(LogAction.CalculatedAgain, actor, id, delivery.ProfileId!.Value, delivery.FileName);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>What another calculation would change.</summary>
    /// <returns>Nothing when it would give the same.</returns>
    internal async Task<ChangedSince?> ChangedSinceAsync(Delivery delivery, CancellationToken cancel)
    {
        var version = delivery.State is DeliveryState.Check or DeliveryState.Done ? await db.Versions.AsNoTracking().SingleOrDefaultAsync(x => db.Profiles.Any(profile => profile.Id == delivery.ProfileId && profile.CurrentVersionId == x.Id), cancel) : null;
        var run = await db.Runs.AsNoTracking().Where(x => x.Id == delivery.RunId).Select(x => new { x.Seen, x.AppVersion, x.VersionNumber }).SingleOrDefaultAsync(cancel);
        if (version is null || run is null)
        {
            return null;
        }

        var isOther = (await inputs.BuildAsync(version.Content, delivery.Answers, cancel)).Input.Seen() != run.Seen;
        return isOther || run.AppVersion != RunHandler.Version ? new ChangedSince(IsProfile: isOther, run.VersionNumber, run.Seen) : null;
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
