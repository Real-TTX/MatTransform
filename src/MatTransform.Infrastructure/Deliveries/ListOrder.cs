using MatTransform.Core.Deliveries;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>Whether a list can be the newest of its supplier. An older one would bring back prices that were replaced in the meantime, and article by article it looks like any other list.</summary>
internal sealed class ListOrder(AppDbContext db, FixedSettings settings, TimeProvider clock)
{
    /// <param name="run">All rows are counted.</param>
    /// <param name="last">The run it was compared with.</param>
    /// <param name="odd">What that has shown.</param>
    /// <returns>The same, and what speaks against the order. What has gone out already is only done once more, and nobody asks when.</returns>
    public async Task<IReadOnlyList<CheckReason>> WithAsync(Delivery delivery, DeliveryRun run, DeliveryRun last, IReadOnlyList<CheckReason> odd, CancellationToken cancel)
    {
        if (delivery.WrittenRunId is not null)
        {
            return odd;
        }

        var earlier = await EarlierFileAsync(delivery, last, cancel) ?? await EarlierPricesAsync(delivery, run, last, cancel);
        return [.. odd.Where(reason => earlier is null || reason.Code != CheckCode.OlderDate), .. new[] { earlier, await TogetherAsync(delivery, cancel) }.OfType<CheckReason>()];
    }

    /// <summary>Somebody has taken last month's file once more. The file that went out last may come again, nothing changes with it.</summary>
    private async Task<CheckReason?> EarlierFileAsync(Delivery delivery, DeliveryRun last, CancellationToken cancel)
    {
        var profile = delivery.ProfileId!.Value;
        var same = await NewestAsync(LastOutput.Of(db, profile, delivery.Id).Where(one => db.Deliveries.Any(x => x.Id == one.DeliveryId && x.Sha256 == delivery.Sha256)), cancel);
        return same?.Id == last.Id ? null : Earlier(CheckCode.EarlierFile, same, same is null ? await PastAsync(db.PastLists.Where(x => x.ProfileId == profile && x.Sha256 == delivery.Sha256), cancel) : null);
    }

    /// <summary>The same list in another file: saved once more, or with another day in it.</summary>
    private async Task<CheckReason?> EarlierPricesAsync(Delivery delivery, DeliveryRun run, DeliveryRun last, CancellationToken cancel)
    {
        if (run.Prices.Length == 0 || run.Prices == last.Prices)
        {
            return null;
        }

        var profile = delivery.ProfileId!.Value;
        var same = await NewestAsync(LastOutput.Of(db, profile, delivery.Id).Where(one => one.Prices == run.Prices), cancel);
        return Earlier(CheckCode.EarlierPrices, same, same is null ? await PastAsync(db.PastLists.Where(x => x.ProfileId == profile && x.Prices == run.Prices), cancel) : null);
    }

    /// <summary>Another list of the supplier came along with this one. The first of them goes its way, and somebody has to say whether the others are newer.</summary>
    private async Task<CheckReason?> TogetherAsync(Delivery delivery, CancellationToken cancel)
    {
        var other = await db.Deliveries.Where(x => x.Import == delivery.Import && x.ProfileId == delivery.ProfileId && x.Id != delivery.Id && x.Sha256 != delivery.Sha256 && (x.Id < delivery.Id || x.WrittenRunId != null))
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.FileName }).FirstOrDefaultAsync(cancel);
        return other is null ? null : CheckReason.Together(other.FileName, other.Id);
    }

    private CheckReason? Earlier(CheckCode code, WentOut? same, DateTime? past) =>
        (same?.At ?? past) is { } at ? CheckReason.Earlier(code, DateOnly.FromDateTime(settings.Local(at)), same?.Delivery, DateOnly.FromDateTime(settings.Now(clock))) : null;

    private static Task<WentOut?> NewestAsync(IQueryable<DeliveryRun> runs, CancellationToken cancel) =>
        runs.OrderByDescending(one => one.EndedAt).ThenByDescending(one => one.Id).Select(one => new WentOut(one.Id, one.DeliveryId, one.EndedAt)).FirstOrDefaultAsync(cancel);

    /// <summary>When a list went out whose delivery was too old to be kept.</summary>
    private static Task<DateTime?> PastAsync(IQueryable<PastList> lists, CancellationToken cancel) => lists.MaxAsync(x => (DateTime?)x.At, cancel);

    private sealed record WentOut(long Id, long Delivery, DateTime At);
}
