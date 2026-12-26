using System.Text.RegularExpressions;

namespace MatTransform.Tests.Structure;

/// <summary>Who may know whom.</summary>
public sealed partial class LayerTests
{
    [Fact]
    public void There_is_no_database_and_no_calculating_in_the_web_project()
    {
        var found = Repository.Files("src/MatTransform.Web", ".cs", ".cshtml").SelectMany(file => Forbidden().Matches(file.Text).Select(match => $"{file.At(match.Index)}: {match.Value}"));
        Repository.Clean(found);
    }

    [Fact]
    public void Core_knows_the_engine_and_nothing_else()
    {
        var project = Assert.Single(Repository.Files("src/MatTransform.Core", ".csproj")).Text;
        Assert.DoesNotMatch("<(PackageReference|FrameworkReference)", project);
        Assert.Equal("../MatTransform.Engine/MatTransform.Engine.csproj", Assert.Single(Reference().Matches(project)).Groups[1].Value);
    }

    [Fact]
    public void The_engine_knows_nothing_of_the_app()
    {
        Assert.DoesNotMatch(Reference(), Assert.Single(Repository.Files("src/MatTransform.Engine", ".csproj")).Text);
        var found = Repository.Files("src/MatTransform.Engine", ".cs").SelectMany(file => App().Matches(file.Text).Select(match => file.At(match.Index)));
        Repository.Clean(found);
    }

    [Fact]
    public void Nothing_comes_from_a_foreign_server()
    {
        var found = Repository.Files("src/MatTransform.Web", ".cshtml", ".html").SelectMany(page => Razor.Tags(page.Text)
            .Where(tag => tag.Name is "script" or "link" or "img" && tag.Attributes.Any(x => x.Key is "src" or "href" && x.Value.Contains("//", StringComparison.Ordinal)))
            .Select(tag => page.At(tag.Start)));
        Repository.Clean(found);
    }

    [GeneratedRegex(@"\b(AppDbContext|DbContext|DbSet|EntityFrameworkCore|Npgsql|FromSql|ExecuteSql|SqlQuery|SourceTable|new Transformation|OutputWriter)\b")]
    private static partial Regex Forbidden();

    [GeneratedRegex(@"\bMatTransform\.(Core|Infrastructure|Web)\b")]
    private static partial Regex App();

    [GeneratedRegex("<ProjectReference Include=\"([^\"]+)\"")]
    private static partial Regex Reference();
}
