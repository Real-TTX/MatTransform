using System.Text.RegularExpressions;

namespace MatTransform.Tests.Structure;

/// <summary>What holds for every file of the app.</summary>
public sealed partial class SourceTests
{
    private const int MostLines = 400;

    private static readonly IReadOnlyList<Source> Code =
    [
        .. new[] { "src/MatTransform.Core", "src/MatTransform.Infrastructure", "src/MatTransform.Web", "tests/MatTransform.Tests" }.SelectMany(folder => Repository.Files(folder, ".cs", ".cshtml", ".js", ".css")),
        .. Repository.Files("tests/e2e", ".js"),
    ];

    [Fact]
    public void No_file_is_longer_than_somebody_can_overlook() =>
        Repository.Clean(Code.Select(file => (file.Path, Lines: file.Text.Count(sign => sign == '\n'))).Where(file => file.Lines > MostLines).Select(file => $"{file.Path}: {file.Lines} lines"));

    [Fact]
    public void Comments_are_in_English()
    {
        var wrong = new List<string>();
        foreach (var file in Code)
        {
            foreach (var (start, end) in Comments(file))
            {
                var words = Quoted().Replace(file.Text[start..end], "");
                wrong.AddRange(German().Matches(words).Select(match => $"{file.At(start)}: {match.Value}"));
            }
        }

        Repository.Clean(wrong);
    }

    [Fact]
    public void A_change_that_is_made_is_never_called_off_in_the_last_moment() =>
        Repository.Clean(Repository.Files("src", ".cs").SelectMany(file => Commit().Matches(file.Text).Select(match => $"{file.At(match.Index)}: CommitAsync without CancellationToken.None")));

    private static IEnumerable<(int Start, int End)> Comments(Source file) => Path.GetExtension(file.Path) switch
    {
        ".cs" => CSharp.Comments(file.Text),
        ".cshtml" => Razor.Comments(file.Text),
        _ => Block().Matches(file.Text).Select(match => (match.Index, match.Index + match.Length)),
    };

    /// <summary>Words of the app itself, which a comment may name.</summary>
    [GeneratedRegex("\"[^\"\n]*\"|„[^“\n]*“|<c>.*?</c>")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"[äöüßÄÖÜ]|\b(und|oder|nicht|wird|eine|der|das|für|wenn)\b")]
    private static partial Regex German();

    [GeneratedRegex(@"/\*.*?\*/|(?<=^|\s)// [^\n]*", RegexOptions.Singleline)]
    private static partial Regex Block();

    [GeneratedRegex(@"\.CommitAsync\((?!CancellationToken\.None\))")]
    private static partial Regex Commit();
}
