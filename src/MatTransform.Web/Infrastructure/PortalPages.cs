using MatTransform.Core.Accounts;

namespace MatTransform.Web.Infrastructure;

/// <summary>The base of every page: texts, who is there, and turning a broken rule into a message at its field.</summary>
public abstract class PortalPage : UiPageModel
{
    protected Visitor Visitor => HttpContext.RequestServices.GetRequiredService<Visitor>();

    protected ClientInfo Client => new(ClientAddress.Of(HttpContext)?.ToString(), Request.Headers.UserAgent);

    protected static string T(string key, params object?[] values) => PageTexts.Get(key, values);

    /// <summary>The field in which the cursor starts: the one with the mistake, else <paramref name="first"/>.</summary>
    public string? FocusOn(string? first = null) => ModelState.FirstOrDefault(field => field.Key.Length > 0 && field.Value?.Errors.Count > 0).Key ?? first;

    /// <summary>Runs a change. False when a rule was broken or somebody else was faster; then the message stands at the form and the page is shown again.</summary>
    protected async Task<bool> TryAsync(Func<Task> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!ModelState.IsValid)
        {
            return false; // a value that does not exist, sent by hand
        }

        try
        {
            await change();
            return true;
        }
        catch (RuleException ex)
        {
            AddError(ex.Field, T(ex.Key, [.. ex.Values]));
        }
        catch (ConflictException)
        {
            AddError(null, T("Page.Conflict"));
        }

        return false;
    }
}

/// <summary>A page for somebody who is signed in.</summary>
public abstract class PersonPage : PortalPage
{
    public Session Session => Visitor.Session ?? throw new InvalidOperationException("Nobody is signed in: the access attribute of the page is wrong.");

    public Person Person => Session.Person;
}
