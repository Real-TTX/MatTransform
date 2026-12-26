using System.Text.RegularExpressions;

namespace MatTransform.Web.Infrastructure;

/// <summary>The icons of the toolkit and the logo, which stand once in every page.</summary>
public sealed partial class Assets
{
    public Assets(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        Sprite = Read(environment, UiAssets.Sprite) + Read(environment, "img/logo-symbol.svg");
        Icons = Name().Matches(Sprite).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    public string Sprite { get; }

    public IReadOnlySet<string> Icons { get; }

    private static string Read(IWebHostEnvironment environment, string path)
    {
        var file = environment.WebRootFileProvider.GetFileInfo(path);
        if (!file.Exists)
        {
            throw new InvalidOperationException($"The file {path} is missing in the program.");
        }

        using var reader = new StreamReader(file.CreateReadStream());
        return reader.ReadToEnd();
    }

    [GeneratedRegex("id=\"mat-i-([a-z0-9-]+)\"")]
    private static partial Regex Name();
}
