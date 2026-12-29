using System.Reflection;
using System.Text.RegularExpressions;
using MatTransform.Web.Infrastructure;
using MatTransform.Web.Pages;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Tests.Structure;

/// <summary>What holds for every page, whoever writes it.</summary>
public sealed partial class PageTests
{
    private static readonly IReadOnlyList<Source> Pages = Repository.Files("src/MatTransform.Web", ".cshtml");

    [Fact]
    public void Every_page_says_once_who_may_open_it()
    {
        Assert.Equal(Pages.Count(page => Razor.WithoutComments(page.Text).TrimStart().StartsWith("@page", StringComparison.Ordinal)), Built.Pages.Count);
        Repository.Clean(Built.Pages.Select(page => (page.File, Access: page.Model.GetCustomAttributes<AccessAttribute>().ToList())).Where(page => page.Access.Count != 1).Select(page => $"{page.File}: {page.Access.Count}"));
    }

    [Fact]
    public void Only_these_pages_are_open_to_everybody() =>
        Assert.Equal(["/error", "/forgot", "/invitation/{token}", "/language", "/login", "/logout", "/register", "/reset"], Built.Pages.Where(page => page.Model.GetCustomAttribute<OpenToAllAttribute>() is not null).Select(page => page.Address).Order());

    [Fact]
    public void No_page_brings_a_script_or_a_style_of_its_own()
    {
        // the content policy forbids them, so they would not even work
        var wrong = new List<string>();
        foreach (var page in Pages.Concat(Repository.Files("src/MatTransform.Web/wwwroot", ".html")))
        {
            foreach (var tag in Razor.Tags(page.Text).Where(tag => !tag.Closes))
            {
                if (tag.Name == "style" || (tag.Name == "script" && !tag.Attributes.ContainsKey("src")))
                {
                    wrong.Add($"{page.At(tag.Start)}: <{tag.Name}>");
                }

                wrong.AddRange(tag.Attributes.Keys.Where(name => name.Equals("style", StringComparison.OrdinalIgnoreCase) || Handler().IsMatch(name)).Select(name => $"{page.At(tag.Start)}: <{tag.Name} {name}=>"));
            }
        }

        Repository.Clean(wrong);
    }

    /// <summary>A closed dialog is still there. A part of it with the name of a part of the page would take what belongs into that one, and the page would stay empty.</summary>
    [Fact]
    public void The_parts_of_a_dialog_have_names_of_their_own()
    {
        var parts = Pages.SelectMany(page => Razor.Tags(page.Text).Where(tag => !tag.Closes && tag.Attributes.ContainsKey("data-part")).Select(tag => (page.Path, Name: tag.Attributes["data-part"]))).ToList();
        var shared = parts.Where(part => part.Path.Contains("/Pages/Shared/", StringComparison.Ordinal)).Select(part => part.Name).ToHashSet();
        Assert.Contains("trial", shared);
        Repository.Clean(parts.Where(part => !part.Path.Contains("/Pages/Shared/", StringComparison.Ordinal) && shared.Contains(part.Name)).Select(part => $"{part.Path}: {part.Name}"));
    }

    [Fact]
    public void Every_form_that_sends_something_carries_its_token()
    {
        // Razor puts the hidden field into every form that posts, but not into one with an address of its own
        Assert.Contains("@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers", Pages.Single(page => page.Path.EndsWith("/Pages/_ViewImports.cshtml", StringComparison.Ordinal)).Text, StringComparison.Ordinal);
        var (forms, wrong) = (0, new List<string>());
        foreach (var page in Pages)
        {
            foreach (var form in Razor.Tags(page.Text).Where(tag => tag is { Name: "form", Closes: false }))
            {
                forms++;
                var posts = form.Attributes.GetValueOrDefault("method", "get").Equals("post", StringComparison.OrdinalIgnoreCase);
                var own = form.Attributes.ContainsKey("action");
                var token = form.Attributes.GetValueOrDefault("asp-antiforgery");
                if (token == "false" || (posts && own && token != "true"))
                {
                    wrong.Add(page.At(form.Start));
                }
            }
        }

        Assert.True(forms > 0);
        Repository.Clean(wrong);

        // and nobody switches the check off, only the page of the errors, which can be asked for with every method
        var open = typeof(SessionCookie).Assembly.GetTypes().Where(type => type.GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>() is not null);
        Assert.Equal([typeof(ErrorModel)], open);
    }

    [Fact]
    public void Every_cell_of_a_table_has_a_label_for_the_phone()
    {
        var cells = Pages.SelectMany(page => Razor.Tags(page.Text).Where(tag => tag is { Name: "td", Closes: false }).Select(tag => (At: page.At(tag.Start), Label: tag.Attributes.GetValueOrDefault("data-label")))).ToList();
        Assert.NotEmpty(cells);
        Repository.Clean(cells.Where(cell => string.IsNullOrWhiteSpace(cell.Label)).Select(cell => cell.At));
    }

    [Fact]
    public void The_app_without_a_network_has_all_the_files_it_keeps()
    {
        var worker = Built.StaticFile("sw.js")!;
        var kept = Kept().Matches(worker[..worker.IndexOf("];", StringComparison.Ordinal)]).Select(match => match.Groups[1].Value).ToList();
        Repository.Clean(kept.Where(path => Built.StaticFile(path) is null));

        var offline = Razor.Tags(Built.StaticFile("offline.html")!).SelectMany(tag => tag.Attributes).Where(x => x.Key is "src" or "href").Select(x => x.Value).ToList();
        Assert.Equal(MatUi.Razor.UiAssets.Stylesheets.Append("/css/mattransform.css"), offline.Where(path => path.EndsWith(".css", StringComparison.Ordinal)));
        Repository.Clean(offline.Except(kept));
    }

    [GeneratedRegex("^on[a-z]+$", RegexOptions.IgnoreCase)]
    private static partial Regex Handler();

    [GeneratedRegex("'(/[^']+)'")]
    private static partial Regex Kept();
}
