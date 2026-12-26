using System.Globalization;
using MatTransform.Infrastructure.Accounts;

namespace MatTransform.Web.Infrastructure;

/// <summary>Headers of every answer. Scripts and styles only from our own files.</summary>
public sealed class SecurityHeaders(RequestDelegate next)
{
    private const string Policy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; frame-src 'none'; object-src 'none'; " +
        "base-uri 'self'; frame-ancestors 'none'; form-action 'self'";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = Policy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        return next(context);
    }
}

/// <summary>Reads the session cookie, once per request.</summary>
public sealed class SessionMiddleware(RequestDelegate next, SessionCookie cookie)
{
    public async Task InvokeAsync(HttpContext context, Visitor visitor, SessionService sessions)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(visitor);
        ArgumentNullException.ThrowIfNull(sessions);
        var nobody = context.Request.Path.StartsWithSegments("/error") || context.Request.Path == Health.Path; // they have to answer without the database, too
        if (visitor.Session is null && !nobody && cookie.Read(context.Request) is { } token)
        {
            visitor.Session = await sessions.FindAsync(token, context.RequestAborted);
            if (visitor.Session is null)
            {
                cookie.Delete(context.Response);
            }
        }

        // what somebody signed in has seen must not come back out of a cache, not even with the back button after signing out
        context.Response.Headers.CacheControl = "no-cache, no-store";
        await next(context);
    }
}

/// <summary>The language: of the account, else of the cookie, else of the browser.</summary>
public sealed class LanguageMiddleware(RequestDelegate next, SessionCookie cookie)
{
    public Task InvokeAsync(HttpContext context, Visitor visitor)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(visitor);
        var language = visitor.Person?.Language ?? cookie.ReadLanguage(context.Request) ?? OfBrowser(context.Request);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(Languages.Read(language));
        return next(context);
    }

    private static string? OfBrowser(HttpRequest request) => request.GetTypedHeaders().AcceptLanguage
        .OrderByDescending(x => x.Quality ?? 1).Select(x => x.Value.ToString().Split('-')[0])
        .FirstOrDefault(code => Languages.All.Contains(code, StringComparer.OrdinalIgnoreCase));
}
