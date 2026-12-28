using System.Globalization;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Profiles;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What a list has taught a supplier it does not belong to, and what still holds: somebody has saved a version on top of it, or may not change the profile.</summary>
/// <param name="Columns">The columns that the profile reads because of it.</param>
public sealed record LessonLeft(long Profile, string Supplier, IReadOnlyList<string> Columns);

/// <summary>
/// The other way round from <see cref="Learning"/>: a list is taken away from a profile. The profile goes back to what the lists that stay have taught, so that the next one is recognised by that
/// and compared with it.
/// </summary>
public sealed class Unlearning(AppDbContext db, VersionWriter versions, LogWriter log)
{
    /// <param name="delivery">Held by the caller, and still a list of the profile.</param>
    /// <param name="profile">Held for update.</param>
    /// <param name="isWrong">Somebody has said that it is not a list of this supplier. Then nothing it has taught holds, even when it was not the last one or no other list is left.</param>
    internal async Task<LessonLeft?> ForgetAsync(Person actor, Delivery delivery, SupplierProfile profile, bool isWrong, CancellationToken cancel)
    {
        var last = await LastOutput.IdAsync(db, profile.Id, delivery.Id, cancel);
        var isLast = await LastOutput.IdAsync(db, profile.Id, 0, cancel) != last;
        if (!isWrong && (!isLast || last is null)) // whoever tidies up has not said that it was wrong
        {
            return null;
        }

        if (isLast)
        {
            await RecallAsync(profile, last, cancel);
        }

        return await TakeBackAsync(actor, delivery, profile, cancel);
    }

    /// <summary>The profile knows the columns and the name of the file that has gone out last.</summary>
    /// <param name="run">The run of that list; nothing when there is none.</param>
    internal async Task RecallAsync(SupplierProfile profile, long? run, CancellationToken cancel)
    {
        var list = await db.Deliveries.AsNoTracking().Where(x => run != null && x.WrittenRunId == run).Select(x => new { x.Found, x.FileName }).SingleOrDefaultAsync(cancel);
        (profile.KnownColumns, profile.FileStem) = ([.. list?.Found?.Columns.Select(column => column.Name) ?? []], list is null ? null : SupplierFile.StemOf(list.FileName));
    }

    /// <summary>Goes back to the newest version that somebody has made or that a list speaks for which stays. In which order the lists leave makes no difference.</summary>
    private async Task<LessonLeft?> TakeBackAsync(Person actor, Delivery delivery, SupplierProfile profile, CancellationToken cancel)
    {
        var all = (await db.Versions.AsNoTracking().Where(x => x.ProfileId == profile.Id).Select(x => new { x.Id, x.Number, x.Title, x.DeliveryId }).ToListAsync(cancel)).ConvertAll(x => new Made(x.Id, x.Number, x.Title, x.DeliveryId));
        var stay = await LastOutput.Of(db, profile.Id, delivery.Id).Select(run => new { run.DeliveryId, run.VersionId }).ToListAsync(cancel);
        var history = new History(all, stay.Select(one => one.DeliveryId).ToHashSet(), [.. stay.Select(one => one.VersionId).OfType<long>()]);
        var current = history.Meant(all.Single(one => one.Id == profile.CurrentVersionId));
        var held = history.HeldFrom(current);
        if (held == current && history.IsSpokenFor(held))
        {
            return null;
        }

        var now = await ColumnsAsync(profile.CurrentVersionId!.Value, cancel);
        if (held == current || !actor.Can(Right.EditProfiles)) // without the right the version stays, and the next list with the old name of the column asks
        {
            var taught = all.Exists(one => one.Delivery == delivery.Id && one.Title.Origin == VersionOrigin.Answered) ? delivery.Answers.Where(answer => answer.Kind == AnswerKind.Always).Select(answer => answer.NewColumn).OfType<string>().Where(now.Contains).ToList() : [];
            return taught.Count == 0 ? null : new LessonLeft(profile.Id, profile.Name, taught);
        }

        var content = await db.Versions.AsNoTracking().Where(x => x.Id == held.Id).Select(x => x.Content).SingleAsync(cancel);
        await versions.AddAsync(actor, profile, content, VersionTitle.Undone(held.Number), all.Max(one => one.Number) + 1, delivery.Id, cancel);
        now.ExceptWith(ColumnsOf(content));
        await ForgetWordsAsync(actor, profile, now, history.Stay, cancel);
        return null;
    }

    /// <summary>The words of the lists that have left go with the columns that the profile does not read any more.</summary>
    private async Task ForgetWordsAsync(Person actor, SupplierProfile profile, HashSet<string> columns, IReadOnlySet<long> stay, CancellationToken cancel)
    {
        var target = await db.Targets.FromSql($"""select * from "Target" where "Id" = {profile.TargetId} for update""").SingleAsync(cancel);
        var words = target.Words.Rows.Where(row => row.LearnedFrom == profile.Name && row is { Delivery: { } from, Word: { } word } && !stay.Contains(from) && columns.Contains(word.Word)).ToList();
        if (words.Count > 0)
        {
            target.Words = new WordList([.. target.Words.Rows.Except(words)]);
            words.ForEach(word => log.Add(LogAction.WordDeleted, Severity.Info, actor, target.Name, word.Word!.Word));
        }
    }

    private async Task<HashSet<string>> ColumnsAsync(long version, CancellationToken cancel) => ColumnsOf(await db.Versions.AsNoTracking().Where(x => x.Id == version).Select(x => x.Content).SingleAsync(cancel));

    private static HashSet<string> ColumnsOf(ProfileContent content) => content.Profile.Fields.Select(field => field.Column?.Trim()).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A version without what it says.</summary>
    /// <param name="Delivery">The list whose answers have made it, as long as that is there.</param>
    private sealed record Made(long Id, int Number, VersionTitle Title, long? Delivery);

    /// <param name="Stay">The lists that have gone out with the profile and still belong to it.</param>
    /// <param name="Used">The versions they were calculated with.</param>
    private sealed record History(IReadOnlyList<Made> Versions, IReadOnlySet<long> Stay, IReadOnlyList<long> Used)
    {
        private readonly HashSet<Made> _used = [.. Versions.Where(one => Used.Contains(one.Id)).Select(one => MeantOf(Versions, one))];

        public Made Meant(Made one) => MeantOf(Versions, one);

        public Made HeldFrom(Made one)
        {
            while (one.Title.Origin == VersionOrigin.Answered && !IsSpokenFor(one) && Versions.FirstOrDefault(before => before.Number == one.Number - 1) is { } before)
            {
                one = Meant(before);
            }

            return one;
        }

        /// <summary>A list that stays has gone out with it or has taught it.</summary>
        public bool IsSpokenFor(Made one) => _used.Contains(one) || (one.Title.Origin == VersionOrigin.Answered && one.Delivery is { } by && Stay.Contains(by));

        /// <summary>Where a lesson was taken back the profile says what an older version says.</summary>
        private static Made MeantOf(IReadOnlyList<Made> versions, Made one)
        {
            while (one.Title.Origin == VersionOrigin.Undone && versions.FirstOrDefault(other => other.Number.ToString(CultureInfo.InvariantCulture) == one.Title.Names![0]) is { } meant)
            {
                one = meant;
            }

            return one;
        }
    }
}
