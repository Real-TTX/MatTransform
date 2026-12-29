using System.Globalization;
using System.Text.RegularExpressions;
using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Engine.Reading;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>
/// Looks at a file for the first time: what it is, and which rows and columns it has. Only here a file is opened that nobody knows yet, because a job survives when the file is too much
/// for the server and ends the program.
/// </summary>
internal sealed class ReadHandler(AppDbContext db, FileStore store, RunGate gate, OpenFiles open, Recognition recognition, LogWriter log, ILogger<ReadHandler> program) : IJobHandler
{
    public const string Name = "read";

    public string Kind => Name;

    public string Lane => FileLane.Name;

    public async Task RunAsync(Job job, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(job);
        var delivery = await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == job.Subject && x.State == DeliveryState.Reading, cancel);
        if (delivery is null)
        {
            return; // done already, by a program that has died right behind it
        }

        // the program has died twice while it read this file
        var change = job.Lost > 1 ? Refuse(new DeliveryReason(FileTrouble.TooLargeForServer)) : await LookAsync(delivery, cancel);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        if (await HoldAsync(delivery.Id, cancel) is { } held)
        {
            change(held);
            if (held.State == DeliveryState.Choosing)
            {
                await recognition.StartAsync(held, cancel);
            }

            await db.SaveChangesAsync(cancel);
            await work.CommitAsync(CancellationToken.None);
        }
    }

    /// <summary>The same file gives the same error, so somebody has to decide whether it is worth another try.</summary>
    public async Task<TimeSpan?> FailAsync(Job job, Exception error)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(error);
        job.Error = error.GetType().Name;
        if (await HoldAsync(job.Subject ?? 0, CancellationToken.None) is { } delivery)
        {
            if (error is OutOfMemoryException)
            {
                Refuse(new DeliveryReason(FileTrouble.TooLargeForServer))(delivery);
            }
            else
            {
                delivery.State = DeliveryState.Failed;
                log.Add(LogAction.FileFailed, Severity.Error, null, delivery.Id, delivery.FileName);
            }
        }

        return null;
    }

    /// <summary>Reads the file once from start to end.</summary>
    /// <returns>What to write down about it.</returns>
    private async Task<Action<Delivery>> LookAsync(Delivery delivery, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            await using var stream = new WatchedStream(store.Open(delivery.Id)) { Stop = limit.Token };
            var kind = await Task.Run(() => stream.Length == 0 ? throw new ReadException(ReadProblem.Empty) : FileKinds.Detect(stream, delivery.FileName), cancel);
            var heavy = FileCheck.Demand(stream, kind);
            using var place = await gate.EnterAsync(GatePlace.Jobs, heavy, cancel);
            if (heavy)
            {
                open.CloseUnused();
            }

            limit.CancelAfter(TimeSpan.FromSeconds(Limits.ReadingSeconds)); // waiting for a place does not count
            return await Task.Run(() => Read(stream, delivery.FileName, limit.Token), cancel);
        }
        catch (ReadException ex)
        {
            program.LogInformation("The file of the delivery {Id} cannot be read: {Message}", delivery.Id, ex.Message);
            return Refuse(DeliveryReason.Of(ex));
        }
        catch (UnreadableException ex)
        {
            return Refuse(new DeliveryReason(ex.Trouble));
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return Refuse(new DeliveryReason(FileTrouble.TooSlow));
        }
    }

    private Action<Delivery> Read(Stream stream, string name, CancellationToken stop)
    {
        using var table = SourceTable.Open(stream, name, mostCells: Limits.Cells, stop: stop);
        if (table.Columns.Any(column => column.Name.Length > Limits.ColumnName))
        {
            throw new UnreadableException(FileTrouble.NoList);
        }

        if (table.RowCount == 0 && table.Lists.Count < 2) // another sheet may have some
        {
            throw new UnreadableException(FileTrouble.NoRows);
        }

        var (kind, rows, columns, found) = (table.Kind, table.RowCount, table.Columns.Count, FoundList.Of(table));
        return delivery =>
        {
            (delivery.State, delivery.Kind, delivery.Rows, delivery.ColumnCount, delivery.Found) = (DeliveryState.Choosing, kind, rows, columns, found);
            log.Add(LogAction.FileRead, Severity.Info, null, delivery.Id, delivery.FileName, rows.ToString(CultureInfo.InvariantCulture), columns.ToString(CultureInfo.InvariantCulture));
        };
    }

    private Action<Delivery> Refuse(DeliveryReason reason) => delivery =>
    {
        (delivery.State, delivery.Reason) = (DeliveryState.Unreadable, reason);
        log.Add(LogAction.FileUnreadable, Severity.Warning, null, delivery.Id, [delivery.FileName, reason.Trouble.ToString(), .. reason.Values]);
    };

    private Task<Delivery?> HoldAsync(long id, CancellationToken cancel) =>
        db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} and "State" = {DeliveryState.Reading} for update""").SingleOrDefaultAsync(cancel);
}

/// <summary>Files are read one after the other: each of them may need a lot of memory.</summary>
internal static class FileLane
{
    public const string Name = "files";
}
