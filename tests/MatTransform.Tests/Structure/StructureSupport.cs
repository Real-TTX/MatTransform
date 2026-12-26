using System.Reflection;
using System.Text.Json;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Razor.Hosting;

namespace MatTransform.Tests.Structure;

/// <summary>A file of the project, as it lies in the repository.</summary>
internal sealed record Source(string Path, string Text)
{
    /// <summary>Where something stands, so that a test that fails leads there.</summary>
    public string At(int index) => $"{Path}({1 + Text.AsSpan(0, index).Count('\n')})";
}

/// <summary>Reads the project itself and no list: a new page is looked at without anybody having to think of it.</summary>
internal static class Repository
{
    private static readonly string[] Made = ["bin", "obj", "TestResults", "node_modules", "Migrations"];

    public static string Root { get; } = Find();

    /// <summary>The files below a folder with one of these endings, without everything that a tool makes.</summary>
    public static IReadOnlyList<Source> Files(string folder, params string[] endings)
    {
        var files = Directory.EnumerateFiles(Path.Combine(Root, folder), "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
            .Where(file => endings.Any(ending => file.EndsWith(ending, StringComparison.Ordinal)) && !file.Split('/').Any(Made.Contains))
            .Order(StringComparer.Ordinal).Select(file => new Source(file, File.ReadAllText(Path.Combine(Root, file)).ReplaceLineEndings("\n"))).ToList();
        Assert.NotEmpty(files);
        return files;
    }

    /// <summary>Fails with everything that was found: a list of xunit shows only its beginning.</summary>
    public static void Clean(IEnumerable<string> wrong)
    {
        var all = wrong.Distinct().ToList();
        Assert.True(all.Count == 0, $"{all.Count} found:\n{string.Join('\n', all)}");
    }

    private static string Find()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "MatTransform.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The tests look at the sources, so they have to run inside of the repository.");
    }
}

/// <summary>The app as it was built.</summary>
internal static class Built
{
    private static readonly JsonElement Map =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MatTransform.Web.staticwebassets.runtime.json"))).RootElement;

    /// <summary>Its pages, each with the address in its first line: <c>/targets/{id:long}</c>.</summary>
    public static IReadOnlyList<(string File, string Address, Type Model)> Pages { get; } =
        [.. typeof(SessionCookie).Assembly.GetCustomAttributes<RazorCompiledItemAttribute>().Where(item => item.Type.IsAssignableTo(typeof(PageBase))).Select(item =>
            (item.Identifier, item.Type.GetCustomAttributes<RazorCompiledItemMetadataAttribute>().SingleOrDefault(x => x.Key == "RouteTemplate")?.Value ?? "", item.Type.GetProperty("Model")!.PropertyType))];

    /// <summary>A file the app serves, its own or one of the toolkit; nothing when it is missing.</summary>
    public static string? StaticFile(string address)
    {
        var path = address.TrimStart('~', '/').Replace("_content/MatUi/", "", StringComparison.Ordinal);
        return Map.GetProperty("ContentRoots").EnumerateArray().Select(root => Path.Combine(root.GetString()!, path)).FirstOrDefault(File.Exists) is { } file ? File.ReadAllText(file) : null;
    }
}
