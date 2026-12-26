using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Core.Settings;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Settings;

/// <summary>The address for links in mails.</summary>
/// <param name="Fixed">It comes from the variables of the installation and cannot be changed in the app.</param>
public sealed record AddressView(string? Url, bool Fixed);

/// <summary>What the page about the system shows; sizes in bytes.</summary>
public sealed record SystemNumbers(string Database, long DatabaseSize, long FreeSpace);

/// <summary>What holds for the whole installation.</summary>
public sealed class SettingService(AppDbContext db, FixedSettings variables, LogWriter log)
{
    public Task<Setting> GetAsync(CancellationToken cancel = default) => db.Settings.AsNoTracking().SingleAsync(cancel);

    public async Task<AddressView> AddressAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return new AddressView(await PublicUrlAsync(cancel), variables.PublicUrl is not null);
    }

    /// <summary>Saves the address; an empty one takes it away.</summary>
    public async Task SaveAddressAsync(Person actor, string? url, CancellationToken cancel = default)
    {
        Check(actor);
        if (variables.PublicUrl is not null)
        {
            throw new ForbiddenException();
        }

        var address = string.IsNullOrWhiteSpace(url) ? null : PublicAddress.TryRead(url, out var read) ? read : throw new RuleException("Rule.Url", "Address");
        var setting = await db.Settings.SingleAsync(cancel);
        if (setting.PublicUrl != address)
        {
            setting.PublicUrl = address;
            log.Add(LogAction.AddressChanged, Severity.Info, actor, address ?? "–");
            await db.SaveAsync(cancel);
        }
    }

    public async Task<SystemNumbers> NumbersAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        var version = await db.Database.SqlQuery<string>($"select split_part(current_setting('server_version'), ' ', 1) as \"Value\"").SingleAsync(cancel);
        var size = await db.Database.SqlQuery<long>($"select pg_database_size(current_database()) as \"Value\"").SingleAsync(cancel);
        return new SystemNumbers("PostgreSQL " + version, size, new DriveInfo(variables.DataFolder).AvailableFreeSpace);
    }

    /// <summary>The address links in mails begin with, or nothing: then no mail with a link goes out.</summary>
    internal async Task<string?> PublicUrlAsync(CancellationToken cancel) => variables.PublicUrl ?? await db.Settings.Select(x => x.PublicUrl).SingleAsync(cancel);

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Manage);
    }
}
