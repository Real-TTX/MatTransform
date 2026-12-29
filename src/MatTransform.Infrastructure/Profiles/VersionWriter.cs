using System.Globalization;
using MatTransform.Core.Accounts;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Profiles;

/// <summary>Gives a profile its next version, whoever has made it. From then on every new list is calculated with it, and so are the ones that wait.</summary>
public sealed class VersionWriter(AppDbContext db, RunInputs inputs, JobQueue jobs, LogWriter log, TimeProvider clock)
{
    /// <summary>The caller holds the profile for update, and nothing that comes behind it: the lists are taken after the profile, but none that somebody holds is waited for.</summary>
    /// <param name="number">The number of the new version.</param>
    /// <param name="delivery">The list it was made with; it goes its own way.</param>
    /// <param name="draft">The draft it was made from. A second click finds the version by it.</param>
    internal async Task AddAsync(Person actor, SupplierProfile profile, ProfileContent content, VersionTitle title, int number, long? delivery, CancellationToken cancel, long draft = 0)
    {
        var before = await db.Versions.AsNoTracking().Where(x => x.Id == profile.CurrentVersionId).Select(x => x.Content).SingleOrDefaultAsync(cancel);
        var version = db.Versions.Add(new ProfileVersion
        {
            ProfileId = profile.Id,
            Number = number,
            Content = content with { Touched = [.. content.Profile.Fields.Select(field => field.FieldId)] }, // whoever saves a proposal has decided for it
            Title = title,
            DraftId = draft,
            DeliveryId = delivery,
            AccountId = actor.Id,
            AuthorName = actor.Name,
            CreateDate = clock.GetUtcNow().UtcDateTime,
        }).Entity;
        await db.SaveChangesAsync(cancel);
        profile.CurrentVersionId = version.Id;
        log.AddProfile(LogAction.ProfileSaved, actor, delivery, profile.Id, profile.Name, number.ToString(CultureInfo.InvariantCulture), EngineJson.Write(title));
        var rules = before is null ? null : (await inputs.BuildAsync(content, cancel)).Named;
        await OpenDeliveries.CalculateAsync(db, jobs, profile, number, actor.Language, delivery, answers => before is null ? [] : ColumnAnswers.For(before, content, answers, rules!), cancel);
    }
}
