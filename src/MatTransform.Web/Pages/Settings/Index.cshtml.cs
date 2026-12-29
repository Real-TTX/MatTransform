using MatTransform.Core.Rights;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings;

/// <summary>The settings begin with the connections.</summary>
[Needs(Right.Manage)]
public sealed class IndexModel : PersonPage
{
    public IActionResult OnGet() => Redirect("/settings/connections");
}
