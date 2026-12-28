using MatTransform.Core.Accounts;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Deliveries;

namespace MatTransform.Web.Infrastructure;

/// <summary>The base of every page: texts, who is there, and turning a broken rule into a message at its field.</summary>
public abstract class PortalPage : UiPageModel
{
    /// <summary>In the data of the view: the only message is that somebody else was faster.</summary>
    public const string OvertakenKey = "Overtaken";

    protected Visitor Visitor => HttpContext.RequestServices.GetRequiredService<Visitor>();

    protected ClientInfo Client => new(ClientAddress.Of(HttpContext)?.ToString(), Request.Headers.UserAgent);

    /// <summary>Where the browser has found the app. Good enough for whoever is looking at the page, never for a link in a mail.</summary>
    protected string Origin => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

    /// <summary>Somebody else was faster: the fields have to show what holds now, not what was typed.</summary>
    protected bool Overtaken { get; private set; }

    /// <summary>What a page says then.</summary>
    protected virtual string OvertakenText => T("Page.Conflict");

    /// <summary>Somebody else was faster, and the form still shows what was typed. Saving it once more takes the place of the other change.</summary>
    public bool Newer { get; private set; }

    /// <summary>The page shows what was typed and is not stored: leaving it loses something.</summary>
    public bool Unsaved => Newer || (!ModelState.IsValid && !Overtaken);

    protected static string T(string key, params object?[] values) => PageTexts.Get(key, values);

    /// <summary>The field in which the cursor starts: the one with the mistake, else <paramref name="first"/>.</summary>
    public string? FocusOn(string? first = null) => ModelState.FirstOrDefault(field => field.Key.Length > 0 && field.Value?.Errors.Count > 0).Key ?? first;

    /// <summary>Runs a change. False when a rule was broken or somebody else was faster; then the message stands at the form and the page is shown again.</summary>
    /// <param name="keepTyped">What was typed is worth more than what holds now: see <see cref="Newer"/>. The page has to take over the new version.</param>
    protected async Task<bool> TryAsync(Func<Task> change, bool keepTyped = false)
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
        catch (ConflictException) when (keepTyped)
        {
            Newer = true;
        }
        catch (ConflictException)
        {
            Overtaken = true;
            ModelState.Clear(); // the fields would prefer what was typed
            AddError(null, OvertakenText);
            ViewData[OvertakenKey] = true;
        }

        return false;
    }
}

/// <summary>A page that signs somebody in or out.</summary>
public abstract class SignInPage(SessionService sessions, SessionCookie cookie) : PortalPage
{
    /// <summary>Goes on with a new session.</summary>
    protected async Task EnterAsync(string token, bool persistent = false)
    {
        await EndAsync(); // its cookie is about to go, and nobody could sign out of it any more
        TempData.Clear(); // a note for the next page was meant for whoever was here before
        cookie.Write(Response, token, persistent);
    }

    /// <summary>Signs out in this browser.</summary>
    protected async Task LeaveAsync()
    {
        await EndAsync();
        TempData.Clear();
        cookie.Delete(Response);
    }

    private async Task EndAsync()
    {
        if (Visitor.Session is { } session)
        {
            await sessions.EndAsync(session.Person, session.Id, Ct);
        }
        else if (Visitor.Half is { } half)
        {
            await sessions.EndAsync(half, Ct);
        }
    }
}

/// <summary>A page for somebody who is signed in.</summary>
public abstract class PersonPage : PortalPage
{
    public const string LeftKey = "Left";

    public Session Session => Visitor.Session ?? throw new InvalidOperationException("Nobody is signed in: the access attribute of the page is wrong.");

    public Person Person => Session.Person;

    /// <summary>The next page says what a list has taught a profile and nobody has taken back, see _Left.cshtml.</summary>
    protected void Tell(LessonLeft? left)
    {
        if (left is not null)
        {
            (TempData[LeftKey], TempData[LeftKey + "Url"]) = (T("Lesson.Left", left.Supplier, string.Join(", ", left.Columns)), $"/profiles/{left.Profile}");
        }
    }
}
