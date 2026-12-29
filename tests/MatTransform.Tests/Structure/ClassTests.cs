using System.Text.RegularExpressions;
using MatUi.Razor;

namespace MatTransform.Tests.Structure;

/// <summary>A class with a wrong name changes nothing, and nothing complains.</summary>
public sealed partial class ClassTests
{
    private static readonly string OwnStyles = string.Join('\n', Repository.Files("src/MatTransform.Web/wwwroot/css", ".css").Select(file => file.Text));

    private static readonly IReadOnlyList<Source> Users = Repository.Files("src/MatTransform.Web", ".cshtml", ".html", ".js", ".cs");

    [Fact]
    public void Every_class_that_is_used_exists()
    {
        var known = Defined().Matches(OwnStyles + string.Join('\n', UiAssets.Stylesheets.Select(path => Built.StaticFile(path)))).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var used = Users.SelectMany(file => Class().Matches(file.Text).SelectMany(match => Name().Matches(match.Value).Select(name => (At: file.At(match.Index), Name: name.Value)))).ToList();
        Assert.True(used.Count > 50, "The classes were not found.");
        Repository.Clean(used.Where(one => !known.Contains(one.Name)).Select(one => $"{one.At}: {one.Name}"));
    }

    [Fact]
    public void Every_own_class_is_used()
    {
        var all = string.Join('\n', Users.Select(file => file.Text));
        Repository.Clean(Defined().Matches(OwnStyles).Select(match => match.Groups[1].Value).Where(name => name.StartsWith("tf-", StringComparison.Ordinal) && !Regex.IsMatch(all, $"(?<![\\w-]){name}(?![\\w-])")));
    }

    [GeneratedRegex(@"\.((?:mat|tf)-[a-z0-9_-]+)")]
    private static partial Regex Defined();

    /// <summary>The value of an attribute up to its end; a quote inside of Razor does not end it.</summary>
    [GeneratedRegex("\\bclass=\"(?:[^\"@]|@\\((?:[^()]|\\([^()]*\\))*\\)|@)*\"")]
    private static partial Regex Class();

    [GeneratedRegex(@"(?<![\w-])(?:mat|tf)-[a-z0-9_-]+")]
    private static partial Regex Name();
}
