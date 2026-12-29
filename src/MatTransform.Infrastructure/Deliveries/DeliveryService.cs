using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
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
public sealed class DeliveryService(AppDbContext db, JobQueue jobs, LogWriter log, FileStore store, OpenFiles open, Counter counter, OrderService orders, QuestionService questions, Unlearning unlearning, TimeProvider clock)
{
    private const int HistoryLines = 100;

    /// <summary>Whether an upload of this size still fits. It lies on the disk twice for a moment: once as the request and once as the file.</summary>
    public bool HasRoomFor(long upload) => store.HasRoomFor(2 * upload);

    /// <summary>Takes files in. One that is refused does not keep the others out.</summary>
    /// <param name="profile">The supplier they come from, when somebody brings them to its page.</param>
    /// <exception cref="RuleException">There is none.</exception>
    public async Task<Arrival> AddAsync(Person actor, IReadOnlyList<SentFile> files, CancellationToken cancel = default, long? profile = null)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count == 0)
        {
            throw new RuleException("Rule.FileMissing");
        }

        var (added, refused, import) = (new List<long>(), new List<RefusedFile>(), Guid.NewGuid());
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
                added.Add(await AddAsync(actor, name, received, profile, import, cancel));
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
            lines = lines.Where(x => EF.Functions.ILike(x.FileName, pattern, SearchPattern.Escape) || EF.Functions.ILike(db.Profiles.Where(profile => profile.Id == x.ProfileId).Select(profile => profile.Name).FirstOrDefault() ?? x.Supplier ?? db.Drafts.Where(draft => draft.ProfileId == null && draft.DeliveryId == x.Id).Select(draft => draft.Name).FirstOrDefault() ?? "", pattern, SearchPattern.Escape));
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
        var results = shown.Where(line => line.State is DeliveryState.Check or DeliveryState.Question).Select(line => line.Id).ToList();
        var reasons = await db.Runs.AsNoTracking().Where(run => results.Contains(run.DeliveryId) && db.Deliveries.Any(x => x.RunId == run.Id)).ToDictionaryAsync(run => run.DeliveryId, run => run.Reasons, cancel);
        var asked = new Dictionary<long, IReadOnlyList<ColumnQuestion>>();
        foreach (var line in shown.Where(line => line.State == DeliveryState.Question))
        {
            asked[line.Id] = await questions.OpenAsync(line.Id, cancel);
        }

        return page with { Rows = [.. shown.Select(line => line with { Draft = drafts.GetValueOrDefault(line.Id), Reasons = reasons.GetValueOrDefault(line.Id) ?? [], Questions = asked.GetValueOrDefault(line.Id) ?? [] })] };
    }

    /// <summary>What has gone out last.</summary>
    public async Task<IReadOnlyList<WrittenLine>> WrittenAsync(Person actor, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var runs = await db.Deliveries.Join(db.Runs, x => x.WrittenRunId, run => run.Id, (x, run) => new { x.Id, x.FileName, x.Supplier, Of = run.Supplier, Run = run.Id, run.VersionId, run.EndedAt, run.Good, run.ByItself })
            .OrderByDescending(x => x.EndedAt).ThenByDescending(x => x.Run).Take(Limits.WrittenShown)
            .Select(x => new { x.Id, x.Run, Name = db.Profiles.Where(profile => db.Versions.Any(version => version.Id == x.VersionId && version.ProfileId == profile.Id)).Select(profile => profile.Name).FirstOrDefault() ?? x.Of ?? x.Supplier, x.FileName, x.EndedAt, x.Good, x.ByItself }).ToListAsync(cancel);
        var ids = runs.Select(run => run.Run).ToList();
        var files = (await db.Files.Where(x => ids.Contains(x.RunId) && x.Kind == OutputFileKind.Output).OrderBy(x => x.Id).Select(x => new { x.RunId, x.Name }).ToListAsync(cancel)).ToLookup(file => file.RunId, file => file.Name);
        return [.. runs.Select(run => new WrittenLine(run.Id, run.Name ?? run.FileName, run.Name is null ? null : run.FileName, run.EndedAt, run.Good, [.. files[run.Run]], run.ByItself))];
    }

    /// <summary>The lists of a supplier that wait for somebody, the newest first.</summary>
    /// <returns>As many as its page shows, and how many there are.</returns>
    internal async Task<(IReadOnlyList<DeliveryLine> Lines, int Count)> OpenOfAsync(long profile, CancellationToken cancel)
    {
        var open = db.Deliveries.Where(x => x.ProfileId == profile && DeliveryStates.Open.Contains(x.State));
        return (await Lines(open).Take(Limits.WrittenShown).ToListAsync(cancel), await open.CountAsync(cancel));
    }

    /// <summary>What became of these files so far.</summary>
    public async Task<ArrivedFiles> ArrivedAsync(Person actor, IReadOnlyList<long> ids, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var there = await db.Deliveries.Where(x => ids.Contains(x.Id)).Select(x => db.Runs.Any(run => run.Id == x.WrittenRunId && run.ByItself)).ToListAsync(cancel);
        return new ArrivedFiles(there.Count, there.Count(byItself => byItself));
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
            [.. lines.Select(line => new HistoryLine(line.CreateDate, line.Level, LogSentence.InHistory(line.Action, line.Values, actor.Language, isAlone: line.ActorName is null), line.ActorName))], draft)
        {
            Supplier = await db.Profiles.Where(profile => profile.Id == one.ProfileId).Select(profile => profile.Name).SingleOrDefaultAsync(cancel) ?? one.Supplier ?? draft?.Supplier,
            ProfileId = one.ProfileId,
            HasOriginal = store.Has(id),
            HasChoice = one.State == DeliveryState.Choosing && await db.Profiles.AnyAsync(cancel),
            CanRelease = OtherProfile.IsPossible(one.State, one.ProfileId is not null),
            CanKeep = OtherProfile.CanKeep(one.State, one.WrittenRunId is not null, one.RunId == one.WrittenRunId),
            CanAnswerAgain = one.State != DeliveryState.Question && one.ProfileId is not null && QuestionService.IsPossible(one.State, one.Answers.Count > 0),
            Changed = await orders.ChangedSinceAsync(one, cancel),
            Last = one is { State: DeliveryState.Check, ProfileId: { } supplier } && await LastOutput.IdAsync(db, supplier, id, cancel) is { } last ? await db.Deliveries.Where(x => x.WrittenRunId == last).Select(x => new EarlierDelivery(x.Id, x.CreateDate)).SingleOrDefaultAsync(cancel) : null,
            Learned = one.State == DeliveryState.Done && one.RunId == one.WrittenRunId ? await db.Versions.Where(x => x.ProfileId == one.ProfileId && x.DeliveryId == id).MaxAsync(x => (int?)x.Number, cancel) : null,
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
    /// <returns>What it has taught its supplier and nobody has taken back.</returns>
    /// <exception cref="RuleException">The file is being read.</exception>
    public async Task<LessonLeft?> DeleteAsync(Person actor, long id, CancellationToken cancel = default)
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

        var profile = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {delivery.ProfileId} for update""").SingleOrDefaultAsync(cancel);
        var left = profile is null ? null : await unlearning.ForgetAsync(actor, delivery, profile, isWrong: false, cancel);

        open.Forget(id);
        db.Deliveries.Remove(delivery);
        log.Add(LogAction.DeliveryDeleted, Severity.Info, actor, delivery.FileName);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        store.Delete(id);
        return left;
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
            db.Profiles.Where(profile => profile.Id == x.ProfileId).Select(profile => profile.Name).FirstOrDefault() ?? x.Supplier ?? db.Drafts.Where(draft => draft.ProfileId == null && draft.DeliveryId == x.Id).Select(draft => draft.Name).FirstOrDefault(), null)
        {
            ByItself = x.State == DeliveryState.Done && db.Runs.Any(run => run.Id == x.WrittenRunId && run.ByItself),
        });

    private async Task<ReceivedFile?> ReceiveAsync(SentFile file, CancellationToken cancel)
    {
        if (file.Size > Limits.PriceList)
        {
            return null;
        }

        await using var content = file.Open();
        return await store.ReceiveAsync(content, Limits.PriceList, cancel);
    }

    private async Task<long> AddAsync(Person actor, string name, ReceivedFile received, long? profile, Guid import, CancellationToken cancel)
    {
        try
        {
            await using var work = await db.Database.BeginTransactionAsync(cancel);
            await StillAllowed.DemandAsync(db, actor, Right.Deliver, cancel);
            var supplier = await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {profile} for share""").AsNoTracking().Select(x => new { x.Id, x.Name }).SingleOrDefaultAsync(cancel); // gone in the meantime? Then the list finds its own
            var delivery = db.Deliveries.Add(new Delivery
            {
                ProfileId = supplier?.Id,
                Supplier = supplier?.Name,
                Import = import,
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
