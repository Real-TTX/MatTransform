using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>What the workbench can do. Every change is stored at once, and every answer shows the whole place anew.</summary>
public sealed partial class WorkbenchService(AppDbContext db, DraftStore drafts, OpenFiles files, Counter counter, BenchMemory memory, LogWriter log, FixedSettings settings, TimeProvider clock)
{
    /// <summary>So long a page waits for the file or for exact numbers. Most lists are counted by then, and nobody sees a number that changes.</summary>
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    /// <summary>More rows than this are not counted in that time, so waiting for them would only make the page slower.</summary>
    private const int SoonCounted = 15_000;

    /// <summary>So long the question for the numbers is held. Then the page hears how far it is.</summary>
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(2);

    /// <summary>So long a change waits for the columns of a file that is read in another way. Without them nothing can be proposed.</summary>
    private static readonly TimeSpan ForColumns = TimeSpan.FromSeconds(10);

    /// <exception cref="NotFoundException">There is no such draft.</exception>
    public async Task<BenchView> ViewAsync(Person actor, long id, BenchPlace place, CancellationToken cancel = default)
    {
        Check(actor);
        return await DrawAsync(actor, await drafts.LoadAsync(actor, id, cancel), place, Short, Short, cancel);
    }

    /// <summary>The same as soon as there is something new to say.</summary>
    /// <param name="isOpen">The page shows rows already. Otherwise it gets them as soon as the file is open, and the numbers later.</param>
    public async Task<BenchView> NumbersAsync(Person actor, long id, BenchPlace place, bool isOpen, CancellationToken cancel = default)
    {
        Check(actor);
        return await DrawAsync(actor, await drafts.LoadAsync(actor, id, cancel), place, Long, isOpen ? Long : Short, cancel);
    }

    /// <param name="change">Gets the profile and the fields of its target.</param>
    /// <exception cref="ConflictException">Somebody else has changed something in the meantime.</exception>
    public Task ChangeAsync(Person actor, long id, int revision, Func<ProfileContent, FieldList, ProfileContent> change, CancellationToken cancel = default)
    {
        Check(actor);
        return drafts.ChangeAsync(actor, id, revision, async draft => draft.Content = change(draft.Content, await FieldsAsync(draft.Content.Target, cancel)), cancel);
    }

    /// <param name="column">Nothing when none belongs to the field any more.</param>
    public async Task SetColumnAsync(Person actor, long id, int revision, string field, string? column, CancellationToken cancel = default)
    {
        Check(actor);
        await drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var loaded = await drafts.LoadAsync(draft, cancel);
            var target = loaded.Run.Target.Fields.Find(field)?.Field ?? throw new NotFoundException();
            var first = column is null || loaded.File is null ? [] : await FirstStepsAsync(loaded, target, column, cancel);
            draft.Content = ProfileEdit.SetColumn(draft.Content, field, column, first);
        }, cancel);
    }

    /// <summary>Reads the file in another way. Fields that nobody has touched get what is proposed for the columns that are there now.</summary>
    /// <exception cref="ConflictException">Somebody else has changed something in the meantime.</exception>
    public Task ReadAsync(Person actor, long id, int revision, Func<ProfileContent, ProfileContent> change, CancellationToken cancel = default)
    {
        Check(actor);
        return drafts.ChangeAsync(actor, id, revision, draft => ReadAsync(draft, change(draft.Content), cancel), cancel);
    }

    /// <exception cref="RuleException">There is no name, or somebody else already makes a profile with it.</exception>
    public async Task RenameAsync(Person actor, long id, int revision, string? name, CancellationToken cancel = default)
    {
        Check(actor);
        var supplier = await ProfileLines.SupplierAsync(db, name, id, cancel);
        await drafts.ChangeAsync(actor, id, revision, draft =>
        {
            if (draft.ProfileId is not null)
            {
                throw new NotFoundException(); // its page has no field for the name
            }

            draft.Content = ProfileEdit.Rename(draft.Content, draft.Name, supplier);
            (draft.Name, draft.NameKey) = (supplier, NameKey.Of(supplier));
            return Task.CompletedTask;
        }, cancel);
    }

    /// <summary>Goes over to another target and takes along what fits there.</summary>
    public async Task MoveAsync(Person actor, long id, int revision, string target, CancellationToken cancel = default)
    {
        Check(actor);
        var into = await db.Targets.Where(x => x.Key == target).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var next = await db.Targets.AsNoTracking().SingleAsync(x => x.Id == into, cancel);
            var outputs = await db.Outputs.Where(x => x.TargetId == next.Id).OrderBy(x => x.Place).Select(x => x.Key).ToListAsync(cancel);
            var found = await FoundAsync(await drafts.LoadAsync(draft, cancel), cancel);
            var proposed = FirstMapping.Of(found?.Columns ?? [], next.Fields, next.Words, draft.Name);
            draft.Content = ProfileEdit.Move(draft.Content, (await FieldsAsync(draft.Content.Target, cancel)).ForEngine(), next.Key, next.Fields.ForEngine(), outputs, proposed);
        }, cancel, into);
    }

    /// <param name="outputs">The keys of the files that are to be made.</param>
    /// <param name="alwaysAsk">Whether the next list waits for a person; nothing leaves that as it is.</param>
    /// <exception cref="ConflictException">One of them is gone, or somebody else has changed something in the meantime.</exception>
    public Task SetOutputsAsync(Person actor, long id, int revision, IReadOnlyList<string> outputs, CancellationToken cancel = default, bool? alwaysAsk = null)
    {
        Check(actor);
        return drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var there = await db.Outputs.Where(x => db.Targets.Any(target => target.Id == x.TargetId && target.Key == draft.Content.Target)).OrderBy(x => x.Place).Select(x => x.Key).ToListAsync(cancel);
            draft.Content = outputs.Except(there).Any() ? throw new ConflictException() : draft.Content with { Outputs = [.. there.Where(outputs.Contains)], AlwaysAsk = alwaysAsk ?? draft.Content.AlwaysAsk };
        }, cancel);
    }

    /// <summary>Has an output made that somebody has just added to the target.</summary>
    public async Task AddOutputAsync(Person actor, long id, string output, CancellationToken cancel = default)
    {
        Check(actor);
        var now = await drafts.FindAsync(actor, id, cancel);
        await SetOutputsAsync(actor, id, now.Revision, [.. now.Content.Outputs, output], cancel);
    }

    /// <summary>The sheet or list that is read is the right one, and nobody misses the others.</summary>
    public Task ConfirmListAsync(Person actor, long id, int revision, CancellationToken cancel = default)
    {
        Check(actor);
        return drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            if (await FoundAsync(await drafts.LoadAsync(draft, cancel), cancel) is { List: { } list, Others: { } others })
            {
                draft.Content = draft.Content with { Profile = draft.Content.Profile with { Reading = draft.Content.Profile.Reading with { List = list } }, KnownLists = others.All };
            }
        }, cancel);
    }

    /// <summary>Reads the file once more as it was found.</summary>
    public Task ResetReadingAsync(Person actor, long id, int revision, CancellationToken cancel = default)
    {
        Check(actor);
        return drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var one = await db.Deliveries.Where(x => x.Id == draft.DeliveryId).Select(x => new { x.Kind, x.Found }).SingleOrDefaultAsync(cancel);
            await ReadAsync(draft, ProfileEdit.Read(draft.Content, ProfileStart.Reading(one?.Kind, one?.Found), null, null), cancel);
        }, cancel);
    }

    /// <summary>The targets somebody can choose from.</summary>
    public async Task<IReadOnlyList<TargetChoice>> TargetsAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return await db.Targets.OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new TargetChoice(x.Key, x.Name)).ToListAsync(cancel);
    }

    /// <summary>What a step would make of values from the file.</summary>
    /// <param name="change">Puts the step into the profile and says where it is.</param>
    /// <returns>Nothing while the file is not open.</returns>
    public async Task<IReadOnlyList<TriedValue>> TryStepAsync(Person actor, long id, string field, int? row, Func<ProfileContent, FieldList, (ProfileContent Content, int At)> change, CancellationToken cancel = default)
    {
        Check(actor);
        var stored = await drafts.FindAsync(actor, id, cancel);
        var (content, at) = change(stored.Content, await FieldsAsync(stored.Content.Target, cancel));
        stored.Content = ProfileCheck.Normalise(content);
        var loaded = await drafts.LoadAsync(stored, cancel);
        if (loaded.File is null || await TryOpenAsync(loaded.File, content.Profile.Reading, Long, cancel) is not { } rented)
        {
            return [];
        }

        using (rented)
        {
            return StepPreview.Run(new BenchSource(loaded.Draft, loaded.Run, rented.File, new BenchCount("", true, false, 0, null, counter.LastOf(id))), field, at, row);
        }
    }

    private async Task<BenchView> DrawAsync(Person actor, LoadedDraft loaded, BenchPlace place, TimeSpan forFile, TimeSpan forNumbers, CancellationToken cancel)
    {
        if (loaded.File is null)
        {
            return BenchViews.Closed(loaded.Draft, place, loaded.Run, new BenchCount("", false, true, 0, null, null), null);
        }

        var job = counter.Start(loaded.Draft.Id, loaded.File, loaded.Run.Input);
        if (!await HasAsync(job.Opened, forFile, cancel) || (job.Opened.IsFaulted && job.IsStopped))
        {
            return BenchViews.Closed(loaded.Draft, place, loaded.Run, new BenchCount(job.Key, false, false, 0, null, null), null);
        }

        if (job.ErrorOf(job.Opened) is { } unreadable)
        {
            return await FailedAsync(loaded, place, job, unreadable, cancel);
        }

        using var rented = await files.RentAsync(loaded.File, loaded.Run.Input.Profile.Reading, cancel);
        if (forNumbers > Short || job.Opened.Result <= SoonCounted)
        {
            await HasAsync(job.Done, forNumbers, cancel);
        }

        if (job.ErrorOf(job.Done) is { } error)
        {
            return await FailedAsync(loaded, place, job, error, cancel);
        }

        var count = new BenchCount(job.Key, IsOpen: true, IsExact: job.Result is not null, job.Rows, job.Opened.Result, job.Result ?? counter.LastOf(loaded.Draft.Id));
        var source = new BenchSource(loaded.Draft, loaded.Run, rented.File, count);
        var view = BenchViews.Open(source, place, loaded.Run, new PersonMemory(memory, loaded.Draft.Id, actor.Id));
        if (count.IsExact)
        {
            await RememberAsync(view, cancel);
        }

        if (place.Station == BenchStation.Output)
        {
            return view with
            {
                Output = OutputViews.Draw(source, loaded.Run, settings.Now(clock)) with { CannotCompare = loaded.Draft.Saved is { } saved && await LastOutput.CannotCompareAsync(db, saved.Profile, cancel) },
            };
        }

        if (place.Station != BenchStation.Reading)
        {
            return view;
        }

        using var automatic = await AutomaticAsync(loaded, cancel);
        return view with { Reading = ReadingViews.Draw(rented.File, automatic?.File, loaded.Run.Input.Profile, count.Tally) };
    }

    /// <summary>The page of the delivery and the start page say how many errors are left, and they do not open the file for that.</summary>
    private Task RememberAsync(BenchView view, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var (id, revision, wrong, old) = (view.Draft.Id, view.Draft.Revision, view.Wrong, now.AddMinutes(-1));
        return db.Drafts.Where(x => x.Id == id && x.Revision == revision && (x.Wrong == null || x.Wrong != wrong || x.CountedAt < old)).ExecuteUpdateAsync(set => set.SetProperty(x => x.Wrong, wrong).SetProperty(x => x.CountedAt, now), cancel);
    }

    /// <summary>The settings of the file are wrong, or it cannot be read at all any more.</summary>
    private async Task<BenchView> FailedAsync(LoadedDraft loaded, BenchPlace place, CountJob job, Exception error, CancellationToken cancel)
    {
        var isOther = loaded.Run.Input.Profile.Reading.Kind is { } set && await KindAsync(loaded, cancel) is { } found && set != found;
        var reason = isOther ? new DeliveryReason(FileTrouble.OtherKind) : CountFailure.Of(error) ?? new DeliveryReason(FileTrouble.Damaged);
        var view = BenchViews.Closed(loaded.Draft, place, loaded.Run, new BenchCount(job.Key, false, true, 0, null, null), reason);
        if (place.Station != BenchStation.Reading)
        {
            return view;
        }

        using var automatic = await AutomaticAsync(loaded, cancel);
        return view with { Reading = ReadingViews.Draw(automatic?.File, loaded.Run.Input.Profile, (error as ReadException)?.Lists) };
    }

    /// <summary>What the file was when it arrived.</summary>
    private Task<FileKind?> KindAsync(LoadedDraft loaded, CancellationToken cancel) => db.Deliveries.Where(x => x.Id == loaded.File!.Delivery).Select(x => x.Kind).SingleOrDefaultAsync(cancel);

    private async Task<RentedFile?> AutomaticAsync(LoadedDraft loaded, CancellationToken cancel) =>
        await TryOpenAsync(loaded.File! with { Kind = await KindAsync(loaded, cancel) ?? loaded.File.Kind }, ReadOptions.Automatic, Long, cancel);

    private async Task ReadAsync(ProfileDraft draft, ProfileContent content, CancellationToken cancel)
    {
        var before = draft.Content.Profile.Reading;
        draft.Content = ProfileCheck.Normalise(content);
        if (draft.Content.Profile.Reading == before)
        {
            return;
        }

        var loaded = await drafts.LoadAsync(draft, cancel);
        if (await FoundAsync(loaded, cancel) is { } found)
        {
            var target = loaded.Run.Target;
            draft.Content = ProfileEdit.Propose(draft.Content, [.. found.Columns.Select(column => column.Name)], FirstMapping.Of(found.Columns, target.Fields, target.Words));
            if (draft.Content.Profile.Reading.List is { } chosen && chosen != before.List)
            {
                draft.Content = draft.Content with { KnownLists = found.Others?.All ?? [] };
            }
        }
    }

    /// <summary>The columns of the file as it is read now; nothing when it cannot be read.</summary>
    private async Task<FoundList?> FoundAsync(LoadedDraft loaded, CancellationToken cancel)
    {
        using var rented = loaded.File is null ? null : await TryOpenAsync(loaded.File, loaded.Draft.Content.Profile.Reading, ForColumns, cancel);
        return rented?.File.Look(FoundList.Of);
    }

    /// <returns>Nothing when the file takes too long, or cannot be read this way.</returns>
    private async Task<RentedFile?> TryOpenAsync(KnownFile file, ReadOptions options, TimeSpan patience, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(patience);
        try
        {
            return await files.RentAsync(file, options, limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return null; // it goes on being opened, and the next one finds it
        }
        catch (Exception ex) when (CountFailure.Of(ex) is not null && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<Step>> FirstStepsAsync(LoadedDraft loaded, TargetField field, string column, CancellationToken cancel)
    {
        using var rented = await TryOpenAsync(loaded.File!, loaded.Draft.Content.Profile.Reading, Long, cancel);
        return rented is null ? [] : rented.File.Look(table => table.IndexOf(column) is var place and >= 0 ? FirstMapping.StepsFor(field, [.. table.Columns[place].SampleValues.Select(value => FoundSample.Of(value, table.Kind))]) : throw new NotFoundException());
    }

    private async Task<FieldList> FieldsAsync(string target, CancellationToken cancel) => await db.Targets.Where(x => x.Key == target).Select(x => x.Fields).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();

    /// <summary>Whether it has ended, well or badly, before the patience does.</summary>
    private static async Task<bool> HasAsync(Task task, TimeSpan patience, CancellationToken cancel) => await Task.WhenAny(task, Task.Delay(patience, cancel)) == task || task.IsCompleted;

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.EditProfiles);
    }
}
