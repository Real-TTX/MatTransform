using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MatTransform.Core.Targets;
using Microsoft.AspNetCore.Html;

namespace MatTransform.Web.Infrastructure;

/// <summary>JSON and XML with their names and values told apart by colour. Everything else stays as it is.</summary>
public static partial class CodeColours
{
    public static IHtmlContent Of(string text, OutputKind kind)
    {
        ArgumentNullException.ThrowIfNull(text);
        return kind switch
        {
            OutputKind.Json => Paint(text, JsonPart(), match => match.Groups["name"].Success ? "tf-code-name" : match.Groups["text"].Success ? "tf-code-text" : "tf-code-word"),
            OutputKind.Xml => Paint(text, XmlPart(), match => match.Groups["note"].Success ? "tf-code-note" : "tf-code-word"),
            _ => new HtmlString(WebUtility.HtmlEncode(text)),
        };
    }

    private static HtmlString Paint(string text, Regex part, Func<Match, string> look)
    {
        var (html, done) = (new StringBuilder(), 0);
        foreach (Match match in part.Matches(text))
        {
            html.Append(WebUtility.HtmlEncode(text[done..match.Index])).Append("<span class=\"").Append(look(match)).Append("\">").Append(WebUtility.HtmlEncode(match.Value)).Append("</span>");
            done = match.Index + match.Length;
        }

        return new HtmlString(html.Append(WebUtility.HtmlEncode(text[done..])).ToString());
    }

    /// <summary>A string in front of a colon is a name.</summary>
    [GeneratedRegex("""(?<name>"(?:[^"\\]|\\.)*"(?=\s*:))|(?<text>"(?:[^"\\]|\\.)*")|\b(?:true|false|null)\b""")]
    private static partial Regex JsonPart();

    [GeneratedRegex("""(?<note><\?.*?\?>|<!--.*?-->)|</?[^\s<>/]+|/?>""", RegexOptions.Singleline)]
    private static partial Regex XmlPart();
}
