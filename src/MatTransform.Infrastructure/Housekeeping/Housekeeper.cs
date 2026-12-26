using MatTransform.Core.Jobs;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatTransform.Infrastructure.Housekeeping;

/// <summary>Clears away every hour what nobody can use any more.</summary>
internal sealed class Housekeeper(IServiceScopeFactory scopes, TimeProvider clock, ILogger<Housekeeper> log) : BackgroundService
{
    private static readonly TimeSpan Round = TimeSpan.FromHours(1);

    /// <summary>So long somebody can see that an invitation has run out or that a mail did not get out.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromDays(7);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ClearAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Housekeeping has to wait: {Message}", ex.Message); // the database may be away; next hour is soon enough
            }

            await Task.Delay(Round, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    internal async Task ClearAsync(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var old = now - Grace;
        await db.Sessions.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync(cancel);
        await db.Links.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync(cancel);
        await db.Invitations.Where(x => x.ExpiresAt < old).ExecuteDeleteAsync(cancel);
        await db.Jobs.Where(x => x.State == JobState.Failed && x.RunAt < old).ExecuteDeleteAsync(cancel);
        await scope.ServiceProvider.GetRequiredService<DeliveryKeeper>().CareAsync(cancel);
    }
}
