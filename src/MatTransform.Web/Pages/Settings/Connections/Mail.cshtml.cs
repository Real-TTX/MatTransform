using System.Globalization;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.Connections;

/// <summary>Connects the mail server. A mail to the own address shows at once whether it works. The first time it also asks for the address with which links in mails begin.</summary>
[Needs(Right.Manage)]
public sealed class MailModel(MailConnection mail, SettingService settings) : PersonPage
{
    private const string UsualPort = "587";

    [BindProperty]
    public string? Host { get; set; }

    [BindProperty]
    public string? Port { get; set; }

    [BindProperty]
    public string? UserName { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public string? From { get; set; }

    [BindProperty]
    public string? Address { get; set; }

    public MailView View { get; private set; } = new(null, false, false, 0, null, 0);

    /// <summary>Nobody has said yet where links in mails lead.</summary>
    public bool NeedsAddress { get; private set; }

    /// <summary>The server is fine, but it does not know the address of the one who connects it.</summary>
    public string? Refused => ModelState.TryGetValue("Recipient", out var own) ? own.Errors.FirstOrDefault()?.ErrorMessage : null;

    public async Task OnGetAsync()
    {
        await LoadAsync();
        (Host, Port, UserName, From) = (View.Server?.Host, View.Server?.Port.ToString(CultureInfo.InvariantCulture) ?? UsualPort, View.Server?.User, View.Server?.From);
        Address = Origin;
    }

    public Task<IActionResult> OnPostSaveAsync() => DoAsync(() => mail.SaveAsync(Person, new MailInput(Host, ReadPort(), UserName, Password, From, Address), Ct), T("Mail.Sent", Person.Email));

    public Task<IActionResult> OnPostTryAsync() => DoAsync(() => mail.TryAsync(Person, Ct), T("Mail.Sent", Person.Email));

    public Task<IActionResult> OnPostDisconnectAsync() => DoAsync(() => mail.DisconnectAsync(Person, Ct), T("Mail.Disconnected"));

    private int? ReadPort() => int.TryParse(Port, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : null;

    private async Task<IActionResult> DoAsync(Func<Task> change, string note)
    {
        if (await TryAsync(change))
        {
            Flash(note);
            return Redirect("/settings/connections");
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        View = await mail.GetAsync(Person, Ct);
        NeedsAddress = (await settings.AddressAsync(Person, Ct)).Url is null;
    }
}
