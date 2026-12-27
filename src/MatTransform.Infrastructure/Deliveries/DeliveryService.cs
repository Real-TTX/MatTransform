using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Workbench;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>The files that arrive. They are read by a job, see <see cref="ReadHandler"/>.</summary>
public sealed class DeliveryService(AppDbContext db, JobQueue jobs, LogWriter log, FileStore store, OpenFiles open, Counter counter, TimeProvider clock)
{
    private const int HistoryLines = 100;

    /// <summary>Whether an upload of this size still fits. It lies on the disk twice for a moment: once as the request and once as the file.</summary>
    public bool HasRoomFor(long upload) => store.HasRoomFor(2 * upload);

    /// <summary>Takes files in. One that is refused does not keep the others out.</summary>
    /// <exception cref="RuleException">There is none.</exception>
    public async Task<Arrival> AddAsync(Person actor, IReadOnlyList<SentFile> files, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count == 0)
        {
            throw new RuleException("Rule.FileMissing");
        }

        var (added, refused) = (new List<long>(), new List<RefusedFile>());
        foreach (var file in files)
        {
            var name = UploadName.Of(file.Name);
            if (added.Count == Limits.Uploads)
            {
                refused.Add(new RefusedFile(name, "Rule.TooManyFiles", [Limits.Uploads]));
            }
            else if (!store.HasRoomFor(file.Size))
            {
                refused.Add(new RefusedFile(name, "Rule.DiskFull", []));
            }
            else if (await ReceiveAsync(file, cancel) is { } received)
            {
                added.Add(await AddAsync(actor, name, received, cancel));
            }
            else
            {
                refused.Add(new RefusedFile(name, "Rule.FileTooLarge", [Limits.PriceList / 1024 / 1024]));
            }
        }

        return new Arrival(added, refused);
    }

    /// <param name="search">A part of the name of the file or of the supplier.</param>
    public async Task<PageOf<DeliveryLine>> ListAsync(Person actor, DeliveryFilter filter, string? search, int page, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var lines = filter switch
        {
            DeliveryFilter.Open => db.Deliveries.Where(x => DeliveryStates.Waiting.Contains(x.State)),
            DeliveryFilter.Done => db.Deliveries.Where(x => x.State == DeliveryState.Done),
            DeliveryFilter.Unreadable => db.Deliveries.Where(x => x.State == DeliveryState.Unreadable),
            _ => db.Deliveries,
        };
        if (SearchPattern.Of(search) is { } pattern)
        {
            lines = lines.Where(x => EF.Functions.ILike(x.FileName, pattern, SearchPattern.Escape) || EF.Functions.ILike(x.Supplier ?? db.Drafts.Where(draft => draft.ProfileId == null && draft.DeliveryId == x.Id).Select(draft => draft.Name).FirstOrDefault() ?? "", pattern, SearchPattern.Escape));
        }

        var total = await lines.CountAsync(cancel);
        page = PageOf<DeliveryLine>.Nearest(page, Limits.DeliveriesAPage, total);
        return new PageOf<DeliveryLine>(await Lines(lines).Skip((page - 1) * Limits.DeliveriesAPage).Take(Limits.DeliveriesAPage).ToListAsync(cancel), page, Limits.DeliveriesAPage, total);
    }

    /// <summary>What waits for a person, the newest first, with what has been done already.</summary>
    public async Task<PageOf<DeliveryLine>> WaitingAsync(Person actor, CancellationToken cancel = default)
    {
        var page = await ListAsync(actor, DeliveryFilter.Open, null, 1, cancel);
        var shown = page.Rows.Take(Limits.WaitingShown).ToList();
        var drafts = await DraftLines.OfAsync(db, [.. shown.Where(line => line.State == DeliveryState.Drafting).Select(line => line.Id)], cancel);
        var checkedOnes = shown.Where(line => line.State == DeliveryState.Check).Select(line => line.Id).ToList();
        var results = await db.Runs.AsNoTracking().Where(run => checkedOnes.Contains(run.DeliveryId) && db.Deliveries.Any(x => x.RunId == run.Id)).Select(run => new { run.DeliveryId, run.Reasons }).ToListAsync(cancel);
        var blocked = results.Where(run => run.Reasons.Any(reason => reason.Blocks)).Select(run => run.DeliveryId).ToHashSet();
        return page with { Rows = [.. shown.Select(line => line with { Draft = drafts.GetValueOrDefault(line.Id), IsBlocked = blocked.Contains(line.Id) })] };
    }

    public Task<int> CountAsync(Person actor, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return db.Deliveries.CountAsync(cancel);
    }

    /// <summary>How many deliveries wait for a person.</summary>
    public Task<int> CountOpenAsync(Person actor, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return db.Deliveries.CountAsync(x => DeliveryStates.Waiting.Contains(x.State), cancel);
    }

    /// <exception cref="NotFoundException">There is no such delivery.</exception>
    public async Task<DeliveryView> GetAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var one = await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        var before = await db.Deliveries.Where(x => x.Sha256 == one.Sha256 && x.Id < id).OrderByDescending(x => x.Id).Select(x => new EarlierDelivery(x.Id, x.CreateDate)).FirstOrDefaultAsync(cancel);
        var lines = await db.Log.AsNoTracking().Where(x => x.DeliveryId == id).OrderByDescending(x => x.Id).Take(HistoryLines).ToListAsync(cancel);
        var draft = one.State == DeliveryState.Drafting ? (await DraftLines.OfAsync(db, [id], cancel)).GetValueOrDefault(id) : null;
        return new DeliveryView(one.Id, one.FileName, one.Size, one.State, one.Reason, one.Kind, one.Rows, one.ColumnCount, one.Found, one.CreateDate, one.PersonName, before,
            [.. lines.Select(line => new HistoryLine(line.CreateDate, line.Level, LogSentence.InHistory(line.Action, line.Values, actor.Language), line.ActorName))], draft)
        {
            Supplier = one.Supplier ?? draft?.Supplier,
            ProfileId = one.ProfileId,
            HasChoice = one.State == DeliveryState.Choosing && await db.Profiles.AnyAsync(cancel),
            CanRelease = OtherProfile.IsPossible(one.State, one.ProfileId is not null, one.WrittenRunId is not null),
        };
    }

    /// <summary>Reads or calculates a file once more after something went wrong. The files that were asked for have to be asked for again.</summary>
    /// <exception cref="ConflictException">Somebody else has done it already.</exception>
    public async Task RetryAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await HoldAsync(actor, id, cancel);
        if (delivery.State != DeliveryState.Failed)
        {
            throw new ConflictException();
        }

        delivery.Reason = null;
        if (delivery.Kind is null)
        {
            delivery.State = DeliveryState.Reading;
            jobs.Add(ReadHandler.Name, FileLane.Name, id, null);
        }
        else if (delivery.ProfileId is null) // the profile is gone, but what is in the file is known
        {
            delivery.State = DeliveryState.Choosing;
        }
        else
        {
            delivery.State = DeliveryState.Calculating;
            jobs.AddRun(id, RunOrder.Judge(actor.Language));
        }

        log.Add(LogAction.FileRetried, Severity.Info, actor, id, delivery.FileName);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>A profile that was begun with it goes too, so whoever deletes it has to be allowed to change profiles. Changes at the profile of a known supplier stay: they need another list.</summary>
    /// <returns>The name of the file, for the note afterwards.</returns>
    /// <exception cref="RuleException">The file is being read.</exception>
    public async Task<string> DeleteAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await HoldAsync(actor, id, cancel);
        if (DeliveryStates.Busy.Contains(delivery.State))
        {
            throw new RuleException(delivery.State == DeliveryState.Reading ? "Rule.StillReading" : "Rule.StillCalculating");
        }

        if (await db.Drafts.SingleOrDefaultAsync(x => x.DeliveryId == id && x.ProfileId == null, cancel) is { } draft)
        {
            await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
            counter.Forget(draft.Id);
            db.Drafts.Remove(draft);
        }

        open.Forget(id);
        db.Deliveries.Remove(delivery);
        log.Add(LogAction.DeliveryDeleted, Severity.Info, actor, delivery.FileName);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        store.Delete(id);
        return delivery.FileName;
    }

    /// <summary>The file as it came. The caller closes it.</summary>
    /// <exception cref="NotFoundException">There is no such delivery, or its file is gone.</exception>
    public async Task<(string Name, Stream Content)> OriginalAsync(Person actor, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var name = await db.Deliveries.Where(x => x.Id == id).Select(x => x.FileName).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        try
        {
            return (name, store.Open(id));
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new NotFoundException();
        }
    }

    private IQueryable<DeliveryLine> Lines(IQueryable<Delivery> deliveries) =>
        deliveries.OrderByDescending(x => x.Id).Select(x => new DeliveryLine(x.Id, x.FileName, x.CreateDate, x.State, x.Rows, x.ColumnCount,
            x.Supplier ?? db.Drafts.Where(draft => draft.ProfileId == null && draft.DeliveryId == x.Id).Select(draft => draft.Name).FirstOrDefault(), null));

    private async Task<ReceivedFile?> ReceiveAsync(SentFile file, CancellationToken cancel)
    {
        if (file.Size > Limits.PriceList)
        {
            return null;
        }

        await using var content = file.Open();
        return await store.ReceiveAsync(content, Limits.PriceList, cancel);
    }

    private async Task<long> AddAsync(Person actor, string name, ReceivedFile received, CancellationToken cancel)
    {
        try
        {
            await using var work = await db.Database.BeginTransactionAsync(cancel);
            await StillAllowed.DemandAsync(db, actor, Right.Deliver, cancel);
            var delivery = db.Deliveries.Add(new Delivery
            {
                FileName = name,
                Size = received.Size,
                Sha256 = received.Sha256,
                CreateDate = clock.GetUtcNow().UtcDateTime,
                AccountId = actor.Id,
                PersonName = actor.Name,
            }).Entity;
            await db.SaveChangesAsync(cancel);
            store.Keep(received, delivery.Id);
            jobs.Add(ReadHandler.Name, FileLane.Name, delivery.Id, null);
            log.Add(LogAction.FileImported, Severity.Info, actor, delivery.Id, name);
            await db.SaveChangesAsync(cancel);
            await work.CommitAsync(CancellationToken.None);
            return delivery.Id;
        }
        catch
        {
            FileStore.Drop(received);
            throw;
        }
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
