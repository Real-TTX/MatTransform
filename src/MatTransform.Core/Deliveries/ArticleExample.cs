using System.Globalization;
using MatTransform.Core.Documents;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>One of the articles that a reason speaks of, so that somebody can look it up.</summary>
/// <param name="Article">What names it, see <see cref="ArticleKey"/>.</param>
/// <param name="Before">What it was last time; nothing when there was nothing.</param>
/// <param name="IsNumber">The two are written the way the reader writes numbers.</param>
public sealed record ArticleExample(string Article, string Now, string? Before = null, bool IsNumber = false)
{
    private const int LongestText = 60;

    internal static ArticleExample Of(PricePair pair) => new(pair.Article, Write(pair.Now), Write(pair.Before), IsNumber: true);

    internal static ArticleExample Of(string article, decimal price) => new(article, Write(price), IsNumber: true);

    internal static ArticleExample Of(string article, Value value) => value.Kind == ValueKind.Number ? Of(article, value.Number) : new(article, CleanText.Cut(value.AsText(), LongestText));

    /// <summary>", e.g. F-10007: 112.40 instead of 11.24".</summary>
    public string Text(string language)
    {
        var name = Article.Replace("\n", " / ", StringComparison.Ordinal);
        return Before is null ? TextCatalog.Get(language, "Check.Example", name, Shown(Now)) : TextCatalog.Get(language, "Check.Example.Before", name, Shown(Now), Shown(Before));

        string Shown(string value) => IsNumber ? decimal.Parse(value, CultureInfo.InvariantCulture).ToString("#,##0.00##", CultureInfo.GetCultureInfo(language)) : value;
    }

    private static string Write(decimal number) => number.ToString(CultureInfo.InvariantCulture);
}
