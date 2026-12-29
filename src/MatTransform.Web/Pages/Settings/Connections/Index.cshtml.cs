using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Settings.Connections;

/// <summary>What MatTransform works with, and whether it does.</summary>
[Needs(Right.Manage)]
public sealed class IndexModel(MailConnection mail, SettingService settings) : PersonPage
{
    public MailView Mail { get; private set; } = new(null, false, false, 0, null, 0);

    /// <summary>Mails go out, but none with a link: nobody has said where it should lead.</summary>
    public bool NeedsAddress { get; private set; }

    public async Task OnGetAsync()
    {
        Mail = await mail.GetAsync(Person, Ct);
        NeedsAddress = Mail.Server is not null && (await settings.AddressAsync(Person, Ct)).Url is null;
    }
}
