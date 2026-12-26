using System.Globalization;
using System.Text.RegularExpressions;

namespace MatTransform.Engine.Writing;

/// <summary>Writes dates after a pattern such as TT.MM.JJJJ hh:mm:ss. MM is the month, mm the minute; everything else stays as it is: Tag TT, JJJJ-MM-TTThh:mm.</summary>
public static partial class DatePattern
{
    /// <summary>
    /// False when letters are left that somebody meant as a part of the date: YYYY, MMMM, HH. They would go out as letters. Minutes without hours are a month with small letters,
    /// and a second month behind the hours is a minute with big ones.
    /// </summary>
    public static bool IsValid(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        var words = Words().Matches(Prepare(pattern)).Select(word => word.Value).ToLookup(word => Date().IsMatch(word));
        var parts = words[true].SelectMany(PartsOf).ToList();
        var hasHours = parts.Contains("hh");
        return parts.Count > 0
            && !words[false].Any(MeansDate().IsMatch)
            && (hasHours || !(parts.Contains("mm") || parts.Contains("ss")))
            && !(hasHours && parts.Count(part => part == "MM") > 1);
    }

    public static string Write(DateTime date, string? pattern, bool withTime) => string.IsNullOrEmpty(pattern)
        ? date.ToString(withTime ? "yyyy-MM-dd'T'HH:mm:ss" : "yyyy-MM-dd", CultureInfo.InvariantCulture)
        : Words().Replace(Prepare(pattern), word => Date().IsMatch(word.Value) ? string.Concat(PartsOf(word.Value).Select(part => Part(date, part))) : word.Value).Replace('\0', 'T');

    private static string Part(DateTime date, string part) => date.ToString(
        part switch
        {
            "JJJJ" => "yyyy",
            "JJ" => "yy",
            "TT" => "dd",
            "hh" => "HH",
            _ => part, // MM, mm and ss mean the same in .NET
        },
        CultureInfo.InvariantCulture);

    /// <summary>The single T in front of the hours, the one of 2027-01-31T08:15, is no day.</summary>
    private static string Prepare(string pattern) => pattern.Replace("TTThh", "TT\0hh", StringComparison.Ordinal);

    private static IEnumerable<string> PartsOf(string word) => Date().Match(word).Groups["part"].Captures.Select(part => part.Value);

    /// <summary>Small and big letters are two words, so vomTT and mmUhr are fine. A word may begin with one big letter.</summary>
    [GeneratedRegex(@"\p{Lu}?\p{Ll}+|\p{Lu}+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    /// <summary>A word that is nothing but date, JJJJMMTT for example. MMMM and JJJJJJ are not.</summary>
    [GeneratedRegex("^(?<part>J{4}(?!J)|JJ(?!J)|TT(?!T)|MM(?!M)|hh(?!h)|mm(?!m)|ss(?!s))+$", RegexOptions.CultureInvariant)]
    private static partial Regex Date();

    /// <summary>A word of letters that are used for dates in German, in English or in programs, and one with a part of the date in it: KWJJ. The mm in Sommer is none.</summary>
    [GeneratedRegex("^[JTMYDHhmsSyjdtfFz]+$|JJ|TT|MM|hh|^mm|^ss", RegexOptions.CultureInvariant)]
    private static partial Regex MeansDate();
}
