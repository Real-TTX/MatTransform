namespace MatTransform.Web.Infrastructure;

/// <summary>The cookies of the app. <c>Secure</c> follows the request, because MatTransform also runs in a home network without HTTPS.</summary>
public sealed class SessionCookie
{
    public const string Name = "mattransform";
    private const string LanguageName = "mattransform.language";
    private static readonly TimeSpan Longest = TimeSpan.FromDays(400);

    public string? Read(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies[Name];
    }

    public void Write(HttpResponse response, string token, bool persistent)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Append(Name, token, Options(response, persistent));
    }

    public void Delete(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Delete(Name, Options(response, false));
    }

    public string? ReadLanguage(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies[LanguageName];
    }

    public void WriteLanguage(HttpResponse response, string? language)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Append(LanguageName, Languages.Read(language), Options(response, true));
    }

    private static CookieOptions Options(HttpResponse response, bool persistent) => new()
    {
        HttpOnly = true,
        Secure = response.HttpContext.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        IsEssential = true,
        MaxAge = persistent ? Longest : null,
    };
}
