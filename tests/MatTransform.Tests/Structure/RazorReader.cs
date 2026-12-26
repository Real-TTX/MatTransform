namespace MatTransform.Tests.Structure;

/// <summary>A tag of a page. The value of an attribute is what stands in the file, together with its Razor.</summary>
internal sealed record Tag(int Start, string Name, bool Closes, IReadOnlyDictionary<string, string> Attributes)
{
    public bool HasClass(string name) => Attributes.GetValueOrDefault("class", "").Split(' ').Contains(name);
}

/// <summary>Just enough of Razor to read the tags of a page: in <c>data-label="@T["Members.One"]"</c> the second quote does not end the value.</summary>
internal static class Razor
{
    /// <summary>The page with spaces instead of its comments, in Razor, HTML and code. Everything stays in its place.</summary>
    public static string WithoutComments(string page) => CSharp.Blank(page, Comments(page));

    public static IEnumerable<(int Start, int End)> Comments(string page)
    {
        for (var at = 0; at < page.Length; at++)
        {
            var end = page.AsSpan(at).StartsWith("@*") ? page.IndexOf("*@", at + 2, StringComparison.Ordinal) + 2
                : page.AsSpan(at).StartsWith("<!--") ? page.IndexOf("-->", at + 4, StringComparison.Ordinal) + 3
                : page.AsSpan(at).StartsWith("// ") && (at == 0 || char.IsWhiteSpace(page[at - 1])) ? page.IndexOf('\n', at) : 0;
            if (end > 0)
            {
                yield return (at, end);
                at = end - 1;
            }
        }
    }

    public static IReadOnlyList<Tag> Tags(string page)
    {
        page = WithoutComments(page);
        var tags = new List<Tag>();
        for (var at = page.IndexOf('<'); at >= 0 && at + 1 < page.Length; at = page.IndexOf('<', at + 1))
        {
            var closes = page[at + 1] == '/';
            var name = Word(page, at + (closes ? 2 : 1));
            if (name.Length > 0 && char.IsAsciiLetterLower(name[0]))
            {
                tags.Add(new Tag(at, name, closes, Attributes(page, at + (closes ? 2 : 1) + name.Length)));
            }
        }

        return tags;
    }

    private static Dictionary<string, string> Attributes(string page, int at)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (at < page.Length && page[at] != '>')
        {
            var name = Word(page, at);
            if (name.Length == 0)
            {
                at = page[at] == '@' ? AfterRazor(page, at) : at + 1;
                continue;
            }

            at += name.Length;
            var value = "";
            if (at + 1 < page.Length && page[at] == '=' && (page[at + 1] is '"' or '\''))
            {
                var (quote, start) = (page[at + 1], at + 2);
                for (at = start; page[at] != quote; at = page[at] == '@' ? AfterRazor(page, at) : at + 1)
                {
                }

                value = page[start..at];
                at++;
            }

            attributes.TryAdd(name, value);
        }

        return attributes;
    }

    /// <summary>Behind <c>@@</c>, <c>@(…)</c> or <c>@Model.Name["x"].Do(y)</c>.</summary>
    private static int AfterRazor(string page, int at)
    {
        at++;
        if (page[at] == '@')
        {
            return at + 1;
        }

        while (at < page.Length)
        {
            var word = Word(page, at, onlyCode: true);
            if (word.Length > 0)
            {
                at += word.Length;
            }
            else if (page[at] is '(' or '[')
            {
                at = CSharp.Close(page, at) + 1;
            }
            else if (page[at] is '.' or '!' or '?' && at + 1 < page.Length && (page[at + 1] is '.' or '[' || Word(page, at + 1, onlyCode: true).Length > 0) && page[at - 1] != '@')
            {
                at++;
            }
            else
            {
                break;
            }
        }

        return at;
    }

    private static string Word(string page, int at, bool onlyCode = false)
    {
        var end = at;
        while (end < page.Length && (char.IsAsciiLetterOrDigit(page[end]) || page[end] == '_' || (!onlyCode && (page[end] is '-' or ':'))))
        {
            end++;
        }

        return page[at..end];
    }
}
