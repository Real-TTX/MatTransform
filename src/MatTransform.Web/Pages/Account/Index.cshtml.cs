using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Account;

/// <summary>The own name and language.</summary>
[SignedIn]
public sealed class IndexModel(AccountService accounts, SessionCookie cookie) : PersonPage
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Language { get; set; }

    public IReadOnlyList<Choice> LanguageChoices { get; } = [.. Languages.All.Select(x => new Choice(x, Languages.Name(x)))];

    /// <summary>Applied and saved at a click, by the script of the toolkit and /account/theme.</summary>
    public IReadOnlyList<(string Theme, string Icon)> Themes { get; } = [("system", "monitor"), (Core.Accounts.Themes.Light, "sun"), (Core.Accounts.Themes.Dark, "moon")];

    public void OnGet() => (Name, Language) = (Person.Name, Person.Language);

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await TryAsync(() => accounts.SaveProfileAsync(Person, Name, Language, Ct)))
        {
            return Page();
        }

        cookie.WriteLanguage(Response, Language);
        Flash(TextCatalog.Get(Languages.Read(Language), "Page.Saved"));
        return Redirect("/account");
    }
}
