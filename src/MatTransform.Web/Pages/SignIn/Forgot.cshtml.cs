using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.SignIn;

/// <summary>Asks for a link for a new password. The answer is the same whether there is an account or not.</summary>
[OpenToAll]
[EnableRateLimiting(RateLimits.Mail)]
public sealed class ForgotModel(ResetService resets) : PortalPage
{
    [BindProperty]
    public string? Email { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool Sent { get; set; }

    /// <summary>Links can go out by mail. Otherwise an administrator hands them over.</summary>
    public bool IsOpen { get; private set; }

    public async Task OnGetAsync() => IsOpen = await resets.IsOpenAsync(Ct);

    public async Task<IActionResult> OnPostAsync()
    {
        var pace = Pace.Start();
        await resets.AskAsync(Email, Ct);
        await pace.EndAsync(Ct);
        return Redirect("/forgot?sent=true");
    }
}
