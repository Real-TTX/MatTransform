using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages;

/// <summary>Changes the language: for the browser and, if somebody is signed in, for their account.</summary>
[OpenToAll]
public sealed class LanguageModel(SessionCookie cookie, AccountService accounts) : PortalPage
{
    public IActionResult OnGet() => Redirect("/");

    public async Task<IActionResult> OnPostAsync(string? language, string? returnUrl)
    {
        cookie.WriteLanguage(Response, language);
        if (Visitor.Person is { } person)
        {
            await accounts.SaveLanguageAsync(person, language, Ct);
        }

        return Back(returnUrl, "/");
    }
}
