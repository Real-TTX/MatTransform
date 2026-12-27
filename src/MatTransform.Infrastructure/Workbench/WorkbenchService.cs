using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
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
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>What the workbench can do. Every change is stored at once, and every answer shows the whole place anew.</summary>
public sealed class WorkbenchService(AppDbContext db, DraftStore drafts, OpenFiles files, Counter counter, BenchMemory memory)
{
    /// <summary>So long a page waits for the file or for exact numbers. Most lists are counted by then, and nobody sees a number that changes.</summary>
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    /// <summary>More rows than this are not counted in that time, so waiting for them would only make the page slower.</summary>
    private const int SoonCounted = 15_000;

    /// <summary>So long the question for the numbers is held. Then the page hears how far it is.</summary>
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(2);

    /// <exception cref="NotFoundException">There is no such draft.</exception>
    public async Task<BenchView> ViewAsync(Person actor, long id, BenchPlace place, CancellationToken cancel = default)
    {
        Check(actor);
        return await DrawAsync(actor, await drafts.LoadAsync(id, cancel), place, Short, Short, cancel);
    }

    /// <summary>The same as soon as there is something new to say.</summary>
    /// <param name="isOpen">The page shows rows already. Otherwise it gets them as soon as the file is open, and the numbers later.</param>
    public async Task<BenchView> NumbersAsync(Person actor, long id, BenchPlace place, bool isOpen, CancellationToken cancel = default)
    {
        Check(actor);
        return await DrawAsync(actor, await drafts.LoadAsync(id, cancel), place, Long, isOpen ? Long : Short, cancel);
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
        var loaded = await drafts.LoadAsync(id, cancel);
        var target = loaded.Run.Target.Fields.Find(field)?.Field ?? throw new NotFoundException();
        var first = column is null || loaded.File is null ? [] : await FirstStepsAsync(loaded, target, column, cancel);
        await drafts.ChangeAsync(actor, id, revision, draft =>
        {
            draft.Content = ProfileEdit.SetColumn(draft.Content, field, column, first);
            return Task.CompletedTask;
        }, cancel);
    }

    /// <exception cref="RuleException">There is no name, or somebody else already makes a profile with it.</exception>
    public async Task RenameAsync(Person actor, long id, int revision, string? name, CancellationToken cancel = default)
    {
        Check(actor);
        var supplier = await SupplierAsync(db, name, id, cancel);
        await drafts.ChangeAsync(actor, id, revision, draft =>
        {
            draft.Name = supplier;
            return Task.CompletedTask;
        }, cancel);
    }

    /// <summary>Goes over to another target and takes along what fits there.</summary>
    public async Task MoveAsync(Person actor, long id, int revision, string target, CancellationToken cancel = default)
    {
        Check(actor);
        await drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var next = await db.Targets.AsNoTracking().SingleOrDefaultAsync(x => x.Key == target, cancel) ?? throw new NotFoundException();
            var outputs = await db.Outputs.Where(x => x.TargetId == next.Id).OrderBy(x => x.Place).Select(x => x.Key).ToListAsync(cancel);
            var found = await db.Deliveries.Where(x => x.Id == draft.DeliveryId).Select(x => x.Found).SingleOrDefaultAsync(cancel);
            var proposed = FirstMapping.Of(found?.Columns ?? [], next.Fields, next.Words);
            draft.Content = ProfileEdit.Move(draft.Content, (await FieldsAsync(draft.Content.Target, cancel)).ForEngine(), next.Key, next.Fields.ForEngine(), outputs, proposed);
        }, cancel);
    }

    /// <summary>Reads the file once more as it was found.</summary>
    public Task ResetReadingAsync(Person actor, long id, int revision, CancellationToken cancel = default)
    {
        Check(actor);
        return drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var one = await db.Deliveries.Where(x => x.Id == draft.DeliveryId).Select(x => new { x.Kind, x.Found }).SingleOrDefaultAsync(cancel);
            draft.Content = ProfileEdit.Read(draft.Content, ProfileStart.Reading(one?.Kind, one?.Found), null, null);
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
        var stored = await db.Drafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        var (content, at) = change(stored.Content, await FieldsAsync(stored.Content.Target, cancel));
        stored.Content = ProfileCheck.Normalise(content);
        var loaded = await drafts.LoadAsync(stored, cancel);
        if (loaded.File is null || await TryRentAsync(loaded.File, content.Profile.Reading, Long, cancel) is not { } rented)
        {
            return [];
        }

        using (rented)
        {
            return StepPreview.Run(new BenchSource(loaded.Draft, loaded.Run, rented.File, new BenchCount("", true, false, 0, null, counter.LastOf(id))), field, at, row);
        }
    }

    /// <summary>The name of a supplier that nobody uses yet.</summary>
    internal static async Task<string> SupplierAsync(AppDbContext db, string? typed, long? except, CancellationToken cancel)
    {
        var name = Typed.Name(typed, "Rule.SupplierMissing", "Name");
        var others = await db.Drafts.Where(x => x.Id != except).Select(x => x.Name).ToListAsync(cancel);
        return others.Exists(other => Core.Common.NameKey.Same(other, name)) ? throw new RuleException("Rule.SupplierTaken", "Name") : name;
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
        if (place.Station != BenchStation.Reading)
        {
            return view;
        }

        using var automatic = await AutomaticAsync(loaded, cancel);
        return view with { Reading = ReadingViews.Draw(rented.File, automatic?.File, loaded.Run.Input.Profile, count.Tally) };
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

    private async Task<RentedFile?> AutomaticAsync(LoadedDraft loaded, CancellationToken cancel)
    {
        try
        {
            return await TryRentAsync(loaded.File! with { Kind = await KindAsync(loaded, cancel) ?? loaded.File.Kind }, ReadOptions.Automatic, Long, cancel);
        }
        catch (Exception ex) when (CountFailure.Of(ex) is not null && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<RentedFile?> TryRentAsync(KnownFile file, ReadOptions options, TimeSpan patience, CancellationToken cancel)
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
    }

    private async Task<IReadOnlyList<Step>> FirstStepsAsync(LoadedDraft loaded, TargetField field, string column, CancellationToken cancel)
    {
        using var rented = await TryRentAsync(loaded.File!, loaded.Draft.Content.Profile.Reading, Long, cancel);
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
