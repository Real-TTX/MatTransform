using System.Globalization;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Mail;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.Connections;

/// <summary>Connects the mail server. A mail to the own address shows at once whether it works.</summary>
[Needs(Right.Manage)]
public sealed class MailModel(MailConnection mail) : PersonPage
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

    public MailView View { get; private set; } = new(null, false, false, 0);

    public async Task OnGetAsync()
    {
        View = await mail.GetAsync(Person, Ct);
        (Host, Port, UserName, From) = (View.Server?.Host, View.Server?.Port.ToString(CultureInfo.InvariantCulture) ?? UsualPort, View.Server?.User, View.Server?.From);
    }

    public Task<IActionResult> OnPostSaveAsync() => DoAsync(() => mail.SaveAsync(Person, new MailInput(Host, ReadPort(), UserName, Password, From), Ct), T("Mail.Sent", Person.Email));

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

        View = await mail.GetAsync(Person, Ct);
        return Page();
    }
}
