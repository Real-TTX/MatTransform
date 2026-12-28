using System.Net;
using Microsoft.AspNetCore.Html;

namespace MatTransform.Web.Infrastructure;

/// <summary>How the name of a file looks in a list.</summary>
public static class FileLook
{
    /// <summary>Up to here a name has room on a phone. Whoever searches in the page finds it in one piece.</summary>
    private const int Short = 24;

    private const int Ending = 6;
    private const int Behind = 8;

    /// <summary>On one line. Where there is no room it is shortened in the middle: what tells the lists of a supplier apart is mostly the number or the date at the end.</summary>
    public static IHtmlContent Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length <= Short)
        {
            return new HtmlString(WebUtility.HtmlEncode(name));
        }

        var ending = Path.GetExtension(name).Length is var length and <= Ending ? length : 0;
        var at = name.Length - ending - Behind;
        at -= char.IsLowSurrogate(name[at]) ? 1 : 0;
        return new HtmlString($"<span class=\"tf-file-name\" title=\"{WebUtility.HtmlEncode(name)}\"><span>{WebUtility.HtmlEncode(name[..at])}</span><span>{WebUtility.HtmlEncode(name[at..])}</span></span>");
    }
}
