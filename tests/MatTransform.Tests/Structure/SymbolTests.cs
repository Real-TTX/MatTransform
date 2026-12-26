using System.Reflection;
using System.Text.RegularExpressions;
using MatTransform.Web.Infrastructure;
using MatUi.Razor;

namespace MatTransform.Tests.Structure;

/// <summary>A symbol with a wrong name is an empty place in the page, and nothing complains.</summary>
public sealed partial class SymbolTests
{
    /// <summary>What takes a symbol as a parameter with the name icon: a new thing or a method, at which place it stands, and how many values there are.</summary>
    private static readonly IReadOnlyList<(string Type, string? Method, int Place, int Count)> Takers = FindTakers();

    [Fact]
    public void Every_symbol_that_is_used_exists()
    {
        var known = Ids(Built.StaticFile(UiAssets.Sprite)!).Concat(Ids(Built.StaticFile("img/logo-symbol.svg")!)).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("mat-i-check", known);

        var used = Repository.Files("src/MatTransform.Web", ".cshtml", ".cs", ".js").SelectMany(file => file.Path[file.Path.LastIndexOf('.')..] switch
        {
            ".cs" => UsedInCode(file, CSharp.WithoutComments(file.Text)),
            ".js" => Named().Matches(file.Text).Select(match => (At: file.At(match.Index), Id: match.Value)),
            _ => UsedInTags(file).Concat(UsedInCode(file, Razor.WithoutComments(file.Text))),
        }).ToList();
        Assert.True(used.Count > 10, "The symbols were not found.");
        Repository.Clean(used.Where(symbol => !known.Contains(symbol.Id)).Select(symbol => $"{symbol.At}: {symbol.Id}"));
    }

    /// <summary><c>&lt;use href="#mat-i-check"&gt;</c>, <c>icon="check"</c> and <c>save-icon="@(edit ? "check" : "plus")"</c>.</summary>
    private static IEnumerable<(string At, string Id)> UsedInTags(Source page)
    {
        foreach (var tag in Razor.Tags(page.Text))
        {
            foreach (var (name, value) in tag.Attributes)
            {
                if (tag.Name == "use" && name.EndsWith("href", StringComparison.Ordinal) && value.StartsWith('#'))
                {
                    yield return (page.At(tag.Start), value[1..]);
                }
                else if (name == "icon" || (name.EndsWith("-icon", StringComparison.Ordinal) && !name.StartsWith("data-", StringComparison.Ordinal)))
                {
                    foreach (var symbol in value.Contains('@', StringComparison.Ordinal) ? CSharp.Strings(value, 0, value.Length).Select(text => text.Value) : [value])
                    {
                        yield return (page.At(tag.Start), "mat-i-" + symbol);
                    }
                }
            }
        }
    }

    private static IEnumerable<(string At, string Id)> UsedInCode(Source file, string code)
    {
        foreach (Match match in Assigned().Matches(code))
        {
            yield return (file.At(match.Index), "mat-i-" + match.Groups[1].Value);
        }

        // "new(" says nothing about its type: only where the type is spoken of, and only if the number of values fits
        foreach (var (type, method, place, count) in Takers.Where(taker => code.Contains(taker.Type, StringComparison.Ordinal)))
        {
            foreach (Match match in Regex.Matches(code, @"(?<![\w.])" + (method is null ? $@"new(?: {type})?\(" : $@"(?:{type}\.)?{Regex.Escape(method)}\(")))
            {
                var arguments = CSharp.Arguments(code, match.Index + match.Length - 1);
                if (arguments.Count > place && (match.Value != "new(" || arguments.Count == count))
                {
                    foreach (var text in CSharp.Strings(code, arguments[place].Start, arguments[place].End).Where(text => match.Value != "new(" || Symbol().IsMatch(text.Value)))
                    {
                        yield return (file.At(text.Start), "mat-i-" + text.Value);
                    }
                }
            }
        }

        foreach (Match table in Table().Matches(code))
        {
            var place = table.Groups[1].Value.Count(sign => sign == ',');
            foreach (var row in CSharp.Arguments(code, table.Index + table.Length - 1).Select(row => CSharp.Arguments(code, code.IndexOf('(', row.Start))))
            {
                foreach (var text in CSharp.Strings(code, row[place].Start, row[place].End))
                {
                    yield return (file.At(text.Start), "mat-i-" + text.Value);
                }
            }
        }
    }

    private static List<(string Type, string? Method, int Place, int Count)> FindTakers()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var takers = new List<(string, string?, int, int)> { ("UiHtml", "Icon", 0, 1) };
        foreach (var type in typeof(SessionCookie).Assembly.GetTypes().Concat(typeof(UiHtml).Assembly.GetExportedTypes()).Where(type => !type.Name.StartsWith('<')))
        {
            foreach (var method in type.GetConstructors(all).Cast<MethodBase>().Concat(type.GetMethods(all)))
            {
                var parameters = method.GetParameters();
                var place = Array.FindIndex(parameters, parameter => parameter.ParameterType == typeof(string) && "icon".Equals(parameter.Name, StringComparison.OrdinalIgnoreCase));
                if (place >= 0)
                {
                    takers.Add((type.Name, method.IsConstructor ? null : method.Name, place, parameters.Length));
                }
            }
        }

        return takers;
    }

    private static IEnumerable<string> Ids(string svg) => Id().Matches(svg).Select(match => match.Groups[1].Value);

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$")]
    private static partial Regex Symbol();

    [GeneratedRegex("<symbol[^>]*\\sid=\"([^\"]+)\"")]
    private static partial Regex Id();

    /// <summary><c>Icon = "check"</c> and <c>icon: "check"</c>.</summary>
    [GeneratedRegex("\\b(?:\\w*Icon = |icon: )\"([^\"]+)\"")]
    private static partial Regex Assigned();

    /// <summary><c>(string Sign, string Icon)[] Systems = [("iPhone", "smartphone"), …]</c>.</summary>
    [GeneratedRegex(@"\(([^()]*)\bstring Icon\b[^()]*\)\[\] \w+ =\s*\[")]
    private static partial Regex Table();

    [GeneratedRegex("(?<=#)(?:mat-i|tf)-[a-z0-9-]+")]
    private static partial Regex Named();
}
