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

/// <summary>
/// The other way round from <see cref="Learning"/>: the list that has gone out last with a profile is taken away from it. The profile goes back to what the list before it has taught, so that the
/// next one is recognised by that and compared with it.
/// </summary>
public sealed class Unlearning(AppDbContext db, VersionWriter versions, LogWriter log)
{
    /// <param name="delivery">Held by the caller, and still a list of the profile.</param>
    /// <param name="profile">Held for update.</param>
    /// <param name="isWrong">Somebody has said that it is not a list of this supplier. Then nothing it has taught holds, even when no other list is left.</param>
    internal async Task ForgetAsync(Person actor, Delivery delivery, SupplierProfile profile, bool isWrong, CancellationToken cancel)
    {
        var last = await LastOutput.IdAsync(db, profile.Id, delivery.Id, cancel);
        if (await LastOutput.IdAsync(db, profile.Id, 0, cancel) == last || (last is null && !isWrong)) // it was not the last one, or there is nothing to go back to
        {
            return;
        }

        await RecallAsync(profile, last, cancel);
        if (actor.Can(Right.EditProfiles)) // otherwise the version stays, and the next list with the old name of the column asks
        {
            await TakeBackAsync(actor, delivery, profile, cancel);
        }
    }

    /// <summary>The profile knows the columns and the name of the file that has gone out last.</summary>
    /// <param name="run">The run of that list; nothing when there is none.</param>
    internal async Task RecallAsync(SupplierProfile profile, long? run, CancellationToken cancel)
    {
        var list = await db.Deliveries.AsNoTracking().Where(x => run != null && x.WrittenRunId == run).Select(x => new { x.Found, x.FileName }).SingleOrDefaultAsync(cancel);
        (profile.KnownColumns, profile.FileStem) = ([.. list?.Found?.Columns.Select(column => column.Name) ?? []], list is null ? null : SupplierFile.StemOf(list.FileName));
    }

    /// <summary>Takes the version back that the answers to this list have made, and their words. Not when somebody has saved another one on top of it: that person has seen what it says.</summary>
    private async Task TakeBackAsync(Person actor, Delivery delivery, SupplierProfile profile, CancellationToken cancel)
    {
        var current = await db.Versions.AsNoTracking().SingleAsync(x => x.Id == profile.CurrentVersionId, cancel);
        if (current.DeliveryId != delivery.Id || current.Title.Origin != VersionOrigin.Answered || await db.Versions.AsNoTracking().SingleOrDefaultAsync(x => x.ProfileId == profile.Id && x.Number == current.Number - 1, cancel) is not { } before)
        {
            return;
        }

        await versions.AddAsync(actor, profile, before.Content, VersionTitle.Back(before.Number), current.Number + 1, delivery.Id, cancel);
        var target = await db.Targets.FromSql($"""select * from "Target" where "Id" = {profile.TargetId} for update""").SingleAsync(cancel);
        var learned = delivery.Answers.Where(answer => answer.Kind == AnswerKind.Always).Select(answer => answer.NewColumn).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var words = target.Words.Rows.Where(row => row.LearnedFrom == profile.Name && learned.Contains(row.Word?.Word)).ToList();
        target.Words = words.Count == 0 ? target.Words : new WordList([.. target.Words.Rows.Except(words)]);
        foreach (var word in words)
        {
            log.Add(LogAction.WordDeleted, Severity.Info, actor, target.Name, word.Word!.Word);
        }
    }
}
