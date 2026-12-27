using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>How far the profiles are that somebody makes with these deliveries.</summary>
internal static class DraftLines
{
    /// <param name="deliveries">Only a few: their profiles are read as a whole.</param>
    public static async Task<IReadOnlyDictionary<long, DraftLine>> OfAsync(AppDbContext db, IReadOnlyList<long> deliveries, CancellationToken cancel)
    {
        if (deliveries.Count == 0)
        {
            return new Dictionary<long, DraftLine>();
        }

        var drafts = await db.Drafts.AsNoTracking().Where(x => x.ProfileId == null && x.DeliveryId != null && deliveries.Contains(x.DeliveryId.Value)).ToListAsync(cancel);
        var keys = drafts.Select(draft => draft.Content.Target).ToList();
        var targets = await db.Targets.Where(x => keys.Contains(x.Key)).ToDictionaryAsync(x => x.Key, x => new { x.Fields, x.UpdateDate }, cancel);
        var rules = await db.Rules.MaxAsync(x => (DateTime?)x.UpdateDate, cancel);
        return drafts.Where(draft => targets.ContainsKey(draft.Content.Target)).ToDictionary(draft => draft.DeliveryId!.Value, draft =>
        {
            var target = targets[draft.Content.Target];
            var fields = target.Fields.Rows;
            var isNew = draft.CountedAt > target.UpdateDate && (rules is null || draft.CountedAt > rules);
            return new DraftLine(draft.Id, draft.Name, fields.Count(field => ProfileEdit.IsFilled(ProfileEdit.Of(draft.Content, field.Field.Id))), fields.Count, isNew ? draft.Wrong : null);
        });
    }
}
