using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Settings;
using MatTransform.Infrastructure.Targets;

namespace MatTransform.Web.Infrastructure;

/// <summary>What happens before the first request.</summary>
internal static class Startup
{
    private const string AdminEmail = "MATTRANSFORM_ADMIN_EMAIL";
    private const string AdminPassword = "MATTRANSFORM_ADMIN_PASSWORD";

    /// <summary>Brings the database up to date and makes the administrator of the settings. False when the app must not start; the log says why.</summary>
    public static async Task<bool> PrepareAsync(WebApplication app)
    {
        if (TrustedProxies.FindWrong(app.Configuration[TrustedProxies.Variable]) is { } wrong)
        {
            app.Logger.LogCritical("{Setting}: \"{Entry}\" is no address and no network. Write it like 172.18.0.2 or 172.18.0.0/16.", TrustedProxies.Variable, wrong);
            return false;
        }

        UiDates.Zone = TimeZoneInfo.FindSystemTimeZoneById(app.Configuration["TimeZone"] ?? "Europe/Berlin");
        await using var scope = app.Services.CreateAsyncScope();
        try
        {
            _ = app.Services.GetRequiredService<FixedSettings>(); // read now, so that a wrong one is noticed before the first mail
            await scope.ServiceProvider.GetRequiredService<DatabaseStarter>().StartAsync();
            await scope.ServiceProvider.GetRequiredService<FolderOwner>().ClaimAsync();
            if (await scope.ServiceProvider.GetRequiredService<AccountService>().SeedAsync(app.Configuration[AdminEmail], app.Configuration[AdminPassword]))
            {
                app.Logger.LogInformation("The first administrator is made from {Setting}.", AdminPassword);
            }

            await scope.ServiceProvider.GetRequiredService<SampleMaker>().MakeMissingAsync();

            return true;
        }
        catch (Exception ex) when (ex is DatabaseStartException or FixedSettingException)
        {
            app.Logger.LogCritical("{Message}", ex.Message);
        }
        catch (RuleException ex)
        {
            // going on would leave the registration open for the first stranger
            app.Logger.LogCritical("{Email} and {Password} make no administrator: {Reason}", AdminEmail, AdminPassword, TextCatalog.Get(Languages.English, ex.Key, [.. ex.Values]));
        }

        return false;
    }
}
