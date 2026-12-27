using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>Finds out whose list has just been read, and has it calculated. Only a list that is recognised for sure may go out without a person.</summary>
internal sealed class Recognition(AppDbContext db, JobQueue jobs, LogWriter log)
{
    /// <param name="delivery">Held by the caller. It stays as it is when nobody can tell.</param>
    public async Task StartAsync(Delivery delivery, CancellationToken cancel)
    {
        var suppliers = await db.Profiles.Where(x => x.CurrentVersionId != null).Select(x => new KnownSupplier(x.Id, x.KnownColumns, x.FileStem)).ToListAsync(cancel);
        var found = ImportMatcher.Find([.. delivery.Found?.Columns.Select(column => column.Name) ?? []], delivery.FileName, suppliers)?.Id;
        var chosen = delivery.ProfileId; // the list was brought to the page of a supplier
        if ((chosen ?? found) is not { } id || await db.Profiles.FromSql($"""select * from "SupplierProfile" where "Id" = {id} for share""").AsNoTracking().SingleOrDefaultAsync(cancel) is not { } profile)
        {
            delivery.ProfileId = null;
            return;
        }

        var language = await db.Accounts.Where(x => x.Id == delivery.AccountId).Select(x => x.Language).SingleOrDefaultAsync(cancel) ?? Languages.German;
        (delivery.State, delivery.ProfileId, delivery.Supplier) = (DeliveryState.Calculating, profile.Id, profile.Name);
        jobs.AddRun(delivery.Id, profile.Id == found ? RunOrder.Go(language) : RunOrder.Judge(language) with { Because = CheckCode.ChosenByHand });
        if (profile.Id == found)
        {
            log.AddProfile(LogAction.ProfileRecognised, null, delivery.Id, profile.Id, profile.Name, delivery.FileName);
        }
    }
}
