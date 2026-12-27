using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>
/// Calculates a delivery with the current version of its profile, and writes the files when somebody has said so. Whatever kills the program on the way leaves only files that nobody knows; the
/// next one begins anew. Only the transaction at the end changes the delivery.
/// </summary>
internal sealed class RunHandler(AppDbContext db, Calculation calculation, FileStore store, RunProgress progress, LogWriter log, TimeProvider clock) : IJobHandler
{
    public const string Name = "run";

    private static readonly string Version = typeof(RunHandler).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    public string Kind => Name;

    public string Lane => FileLane.Name;

    public async Task RunAsync(Job job, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(job);
        var delivery = await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == job.Subject && x.State == DeliveryState.Calculating, cancel);
        if (delivery is null)
        {
            return; // done already, by a program that has died right behind it
        }

        if (job.Lost > 1) // the program has died twice while it calculated this file
        {
            await StopAsync(delivery.Id, new DeliveryReason(FileTrouble.TooLargeForServer));
            await db.SaveChangesAsync(cancel);
            return;
        }

        var profile = await db.Profiles.AsNoTracking().SingleAsync(x => x.Id == delivery.ProfileId, cancel);
        var version = await db.Versions.AsNoTracking().SingleAsync(x => x.Id == profile.CurrentVersionId, cancel);
        var order = EngineJson.Read<RunOrder>(job.Payload!);
        using var files = new MadeFiles(store, delivery.Id);
        try
        {
            var started = clock.GetUtcNow().UtcDateTime;
            var (run, columns) = await calculation.RunAsync(delivery, profile, version, order, files, cancel);
            (run.StartedAt, run.EndedAt, run.AppVersion) = (started, clock.GetUtcNow().UtcDateTime, Version);
            files.Keep();
            await StoreAsync(job, order, profile, run, files, columns, cancel);
        }
        finally
        {
            progress.End(delivery.Id);
        }
    }

    /// <summary>The same file and the same profile give the same error, so somebody has to decide whether it is worth another try.</summary>
    public async Task<TimeSpan?> FailAsync(Job job, Exception error)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(error);
        job.Error = error.GetType().Name;
        await StopAsync(job.Subject ?? 0, error switch
        {
            DiskFullException => new DeliveryReason(FileTrouble.DiskFull),
            OutOfMemoryException => new DeliveryReason(FileTrouble.TooLargeForServer),
            RegexMatchTimeoutException or OperationCanceledException => new DeliveryReason(FileTrouble.TooSlow),
            _ => null,
        });
        return null;
    }

    /// <summary>The files that were written before stay as they are.</summary>
    private async Task StopAsync(long id, DeliveryReason? reason)
    {
        if (await HoldAsync(id, CancellationToken.None) is { } delivery)
        {
            (delivery.State, delivery.Reason) = (DeliveryState.Failed, reason);
            log.Add(LogAction.CalculationFailed, Severity.Error, null, delivery.Id, delivery.FileName);
        }
    }

    /// <summary>Gives the delivery its result and its files in one step, and takes the old ones away.</summary>
    private async Task StoreAsync(Job job, RunOrder order, SupplierProfile profile, DeliveryRun run, MadeFiles files, IReadOnlyList<string> columns, CancellationToken cancel)
    {
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var mine = await db.Jobs.AnyAsync(x => x.Id == job.Id && x.Attempt == job.Attempt && x.State == JobState.Running, cancel);
        if (!mine || await HoldAsync(run.DeliveryId, cancel) is not { } delivery)
        {
            return; // somebody else has done it in the meantime
        }

        db.Runs.Add(run);
        await db.SaveChangesAsync(cancel);
        var written = files.Files.Count > 0;
        foreach (var file in files.Files)
        {
            file.RunId = run.Id;
            db.Files.Add(file);
        }

        (delivery.RunId, delivery.Reason, delivery.State) = (run.Id, null, written ? DeliveryState.Done : DeliveryState.Check);
        if (written)
        {
            delivery.WrittenRunId = run.Id;
            var stem = SupplierFile.StemOf(delivery.FileName);
            await db.Profiles.Where(x => x.Id == profile.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.KnownColumns, columns).SetProperty(x => x.FileStem, stem), cancel);
        }

        await LogAsync(order, profile, run, delivery, files.Files, cancel);
        await db.SaveChangesAsync(cancel);
        var keep = delivery.WrittenRunId;
        var old = await db.Files.Where(x => x.RunId != keep && db.Runs.Any(other => other.Id == x.RunId && other.DeliveryId == delivery.Id)).Select(x => x.StoredAs).ToListAsync(cancel);
        await db.Runs.Where(x => x.DeliveryId == delivery.Id && x.Id != run.Id && x.Id != keep).ExecuteDeleteAsync(cancel);
        cancel.ThrowIfCancellationRequested();
        files.Release();
        await work.CommitAsync(CancellationToken.None);
        store.Delete(delivery.Id, old);
    }

    private async Task LogAsync(RunOrder order, SupplierProfile profile, DeliveryRun run, Delivery delivery, IReadOnlyList<OutputFile> files, CancellationToken cancel)
    {
        if (files.Count == 0)
        {
            log.AddCalculated(LogAction.Calculated, null, delivery, profile, delivery.FileName, Of(run.Good), Of(run.HeldBack));
            return;
        }

        var actor = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == order.Account, cancel);
        log.AddCalculated(LogAction.FilesWritten, actor, delivery, profile, delivery.FileName, Of(run.Good), Of(run.HeldBack), Of(files.Count(file => file.Kind == OutputFileKind.Output)));

        static string Of(int number) => number.ToString(CultureInfo.InvariantCulture);
    }

    private Task<Delivery?> HoldAsync(long id, CancellationToken cancel) =>
        db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} and "State" = {DeliveryState.Calculating} for update""").SingleOrDefaultAsync(cancel);
}
