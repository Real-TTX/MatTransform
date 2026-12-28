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
using MatTransform.Core.Rights;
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
internal sealed class RunHandler(AppDbContext db, Calculation calculation, RunInputs inputs, Learning learning, FileStore store, JobQueue jobs, RunProgress progress, LogWriter log, TimeProvider clock) : IJobHandler
{
    public const string Name = "run";

    /// <summary>The program that calculates.</summary>
    internal static readonly string Version = typeof(RunHandler).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    /// <summary>The name on the files that a job is writing.</summary>
    internal static string OwnerOf(Job job) => string.Create(CultureInfo.InvariantCulture, $"{job.Kind}-{job.Id}-{job.Attempt}");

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
        if (job.Lost > 0) // the program has died on the way, and what it had written until then is of no use
        {
            store.ClearHalf(Enumerable.Range(1, job.Attempt - 1).Select(attempt => OwnerOf(new Job { Kind = job.Kind, Id = job.Id, Attempt = attempt })).ToHashSet(StringComparer.Ordinal));
        }

        using var files = new MadeFiles(store, delivery.Id, OwnerOf(job));
        try
        {
            var started = clock.GetUtcNow().UtcDateTime;
            var done = await calculation.RunAsync(delivery, profile, version, order, files, cancel);
            (done.Run.StartedAt, done.Run.EndedAt, done.Run.AppVersion) = (started, clock.GetUtcNow().UtcDateTime, Version);
            files.Keep(done.Run.EndedAt);
            await StoreAsync(job, order, version, done, files, cancel);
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

    /// <summary>Gives the delivery its result and its files in one step, and takes the old ones away. Files of outputs that nobody wanted anew stay.</summary>
    private async Task StoreAsync(Job job, RunOrder order, ProfileVersion version, Calculated done, MadeFiles files, CancellationToken cancel)
    {
        var (run, written) = (done.Run, files.HasOutput);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var mine = await db.Jobs.AnyAsync(x => x.Id == job.Id && x.Attempt == job.Attempt && x.State == JobState.Running, cancel);
        if (!mine || await HoldAsync(run.DeliveryId, cancel) is not { } delivery)
        {
            return; // somebody else has done it in the meantime
        }

        var profile = await (written // then the profile changes too
            ? db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {version.ProfileId} for update""")
            : db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {version.ProfileId} for share""")).SingleAsync(cancel);
        if (await AgainAsync(order, version, profile, delivery, done, written, cancel) is { } again)
        {
            jobs.AddRun(delivery.Id, again);
            await db.SaveChangesAsync(cancel);
            await work.CommitAsync(CancellationToken.None);
            return;
        }

        var before = delivery.WrittenRunId;
        db.Runs.Add(run);
        await db.SaveChangesAsync(cancel);
        foreach (var file in files.Files)
        {
            file.RunId = run.Id;
            db.Files.Add(file);
        }

        (delivery.RunId, delivery.Reason, delivery.ReadColumns) = (run.Id, null, done.Columns ?? delivery.ReadColumns);
        delivery.State = written || (order.Mode == RunMode.Write && run.IsBlocked && before is not null) ? DeliveryState.Done // what has gone out stays out, even when it could not be done again
            : run.Reasons.Any(reason => reason.Code == CheckCode.ColumnsMissing) ? DeliveryState.Question
            : DeliveryState.Check;
        if (written)
        {
            var anew = files.Files.Select(file => file.OutputKey).ToList();
            await db.Files.Where(x => x.RunId == before && x.Kind == OutputFileKind.Output && !anew.Contains(x.OutputKey) && db.Runs.Any(old => old.Id == before && db.Versions.Any(one => one.Id == old.VersionId && one.ProfileId == profile.Id)))
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.RunId, run.Id), cancel); // those of another supplier go
            delivery.WrittenRunId = run.Id;
            run.ByItself = order is { Mode: RunMode.Judge, Account: null };
            (profile.KnownColumns, profile.FileStem) = ([.. delivery.Found?.Columns.Select(column => column.Name) ?? []], SupplierFile.StemOf(delivery.FileName));
            if (order.Version == version.Number && profile.CurrentVersionId == version.Id)
            {
                profile.AskNext = null; // a person has seen what comes of it: such a list never goes out by itself
            }

            run.Basis = (await inputs.BuildAsync(await learning.LearnAsync(delivery, profile, cancel), cancel)).Input.Basis();
        }

        await LogAsync(order, profile, run, delivery, [.. files.Files.Where(file => file.Kind == OutputFileKind.Output)], cancel);
        await db.SaveChangesAsync(cancel);
        var keep = delivery.WrittenRunId;
        var old = await db.Files.Where(x => x.RunId != run.Id && x.RunId != keep && db.Runs.Any(other => other.Id == x.RunId && other.DeliveryId == delivery.Id)).Select(x => x.StoredAs).ToListAsync(cancel);
        await db.Runs.Where(x => x.DeliveryId == delivery.Id && x.Id != run.Id && x.Id != keep).ExecuteDeleteAsync(cancel);
        cancel.ThrowIfCancellationRequested();
        files.Release();
        await work.CommitAsync(CancellationToken.None);
        store.Delete(delivery.Id, old);
    }

    /// <summary>
    /// Whether the result still counts. Files that somebody has asked for were seen by that person as they are. Files that nobody has seen may only go out when nothing has changed since they were
    /// judged: not the profile, its target or a rule, and not the list they were compared with.
    /// </summary>
    /// <returns>What is to be calculated instead; nothing when it counts.</returns>
    private async Task<RunOrder?> AgainAsync(RunOrder order, ProfileVersion version, SupplierProfile profile, Delivery delivery, Calculated done, bool written, CancellationToken cancel)
    {
        var byHand = RunOrder.Judge(order.Language, order.Version ?? version.Number);
        if (written && order.Mode == RunMode.Write)
        {
            return null;
        }

        if (profile.CurrentVersionId != version.Id)
        {
            return byHand;
        }

        if (!written)
        {
            return null;
        }

        if (profile.AskNext != done.AskNext) // something was restored while it was calculated
        {
            return byHand;
        }

        if (order.Account is { } account && !(await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == account && !x.Disabled, cancel) is { } person && person.Role.Has(Right.Deliver)))
        {
            return byHand with { Because = CheckCode.AnsweredByOther };
        }

        return (await inputs.BuildAsync(version.Content, delivery.Answers, cancel)).Input.Seen() != done.Run.Seen ? byHand with { Seen = done.Run.Seen }
            : await LastOutput.IdAsync(db, profile.Id, delivery.Id, cancel) != done.Last ? order
            : null;
    }

    private async Task LogAsync(RunOrder order, SupplierProfile profile, DeliveryRun run, Delivery delivery, IReadOnlyList<OutputFile> files, CancellationToken cancel)
    {
        if (delivery.State == DeliveryState.Question)
        {
            log.AddCalculated(LogAction.ColumnMissing, null, delivery, profile, delivery.FileName, string.Join(", ", run.Reasons.First(reason => reason.Code == CheckCode.ColumnsMissing).Values));
            return;
        }

        if (files.Count == 0)
        {
            log.AddCalculated(LogAction.Calculated, null, delivery, profile, delivery.FileName, Of(run.Good), Of(run.HeldBack), Of(run.Dropped));
            return;
        }

        var actor = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == order.Account, cancel);
        log.AddCalculated(LogAction.FilesWritten, actor, delivery, profile, delivery.FileName, Of(run.Good), Of(run.HeldBack), Of(files.Count), Of(run.Dropped));

        static string Of(int number) => number.ToString(CultureInfo.InvariantCulture);
    }

    private Task<Delivery?> HoldAsync(long id, CancellationToken cancel) =>
        db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} and "State" = {DeliveryState.Calculating} for update""").SingleOrDefaultAsync(cancel);
}
