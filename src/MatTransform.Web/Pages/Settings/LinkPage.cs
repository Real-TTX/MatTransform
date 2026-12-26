using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Settings;

/// <summary>
/// A page of the administrators that can hand out a link. The link stands only in the answer that makes it, never in a cookie for the next page: several people may share a browser.
/// </summary>
public abstract class LinkPage(SettingService settings) : PersonPage
{
    /// <summary>The whole link: with the address of the installation, or as long as nobody has set one, with that under which the administrator works.</summary>
    protected async Task<OnceLink> LinkAsync(string text, string path) => new(text, ((await settings.AddressAsync(Person, Ct)).Url ?? Origin) + path);
}
