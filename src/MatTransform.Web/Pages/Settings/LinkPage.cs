using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Settings;

/// <summary>A page of the administrators that can hand out a link. The path waits for the next page in a cookie only the app can read, and is shown there once.</summary>
public abstract class LinkPage(SettingService settings) : PersonPage
{
    /// <summary>For the next page.</summary>
    protected void Hand(string key, string path) => TempData[key] = path;

    /// <summary>The whole link: with the address of the installation, or as long as nobody has set one, with that under which the administrator works.</summary>
    protected async Task<string?> TakeAsync(string key) =>
        TempData[key] is string path ? ((await settings.AddressAsync(Person, Ct)).Url ?? $"{Request.Scheme}://{Request.Host}{Request.PathBase}") + path : null;
}
