using System.Globalization;
using System.Text.RegularExpressions;

namespace MatTransform.Engine.Writing;

/// <summary>Writes dates after a pattern such as TT.MM.JJJJ hh:mm:ss. MM is the month, mm the minute; everything else stays as it is: Tag TT, JJJJ-MM-TTThh:mm.</summary>
public static partial class DatePattern
{
    /// <summary>
    /// False when letters are left that somebody meant as a part of the date: YYYY, dd, HH. They would go out as letters. Minutes without hours are a month with small letters,
    /// and a second month behind the hours is a minute with big ones.
    /// </summary>
    public static bool IsValid(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        var parts = Parts().Matches(pattern).Select(part => part.Value).ToList();
        var hasHours = parts.Contains("hh");
        return parts.Count > 0
            && !Leftover().IsMatch(Parts().Replace(pattern, "\0"))
            && (hasHours || !(parts.Contains("mm") || parts.Contains("ss")))
            && !(hasHours && parts.Count(part => part == "MM") > 1);
    }

    public static string Write(DateTime date, string? pattern, bool withTime) => string.IsNullOrEmpty(pattern)
        ? date.ToString(withTime ? "yyyy-MM-dd'T'HH:mm:ss" : "yyyy-MM-dd", CultureInfo.InvariantCulture)
        : Parts().Replace(pattern, part => date.ToString(
            part.Value switch
            {
                "JJJJ" => "yyyy",
                "JJ" => "yy",
                "TT" => "dd",
                "hh" => "HH",
                var same => same, // MM, mm and ss mean the same in .NET
            },
            CultureInfo.InvariantCulture));

    [GeneratedRegex("JJJJ|JJ|TT|MM|hh|mm|ss", RegexOptions.CultureInvariant)]
    private static partial Regex Parts();

    /// <summary>A word of letters that are used for dates in German or English. A single T in front of the hours is the one of 2027-01-31T08:15.</summary>
    [GeneratedRegex(@"(?<!\p{L})(?!T'?\0)[JTMYDHhmsSyjdt]+(?!\p{L})", RegexOptions.CultureInvariant)]
    private static partial Regex Leftover();
}
