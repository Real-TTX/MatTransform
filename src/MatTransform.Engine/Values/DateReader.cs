using System.Globalization;
using System.Text.RegularExpressions;

namespace MatTransform.Engine.Values;

/// <summary>What stands first in a date with slashes: 05/04/2026 is the fifth of April or the fourth of May.</summary>
public enum DateStyle
{
    DayFirst,
    MonthFirst,
}

public enum DateEvidence
{
    /// <summary>No date at all.</summary>
    None,

    /// <summary>A date that can only be read in one way: 2026-04-05 or 05.04.2026.</summary>
    Plain,
    DayFirst,
    MonthFirst,

    /// <summary>A date that means another day in each style: 05/04/2026.</summary>
    Either,
}

public static partial class DateReader
{
    // Days since 30 December 1899, the way Excel counts: 1927 to 2099. Below that a number of five digits is hardly a date.
    private const int FirstSerial = 10_000;
    private const int LastSerial = 73_050;

    public static Outcome Read(string text, DateStyle style) => Read(text, style, zone: null, out _);

    /// <param name="zone">Where the user is. A time with its own zone, 23:00Z, becomes the time there; without a zone it stays as it is written.</param>
    /// <param name="zoneIgnored">The time is given for London, and nobody has said where the user is.</param>
    internal static Outcome Read(string text, DateStyle style, TimeZoneInfo? zone, out bool zoneIgnored)
    {
        zoneIgnored = false;
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return Value.Empty;
        }

        if (!TryRead(trimmed, style, out var date, out var offset))
        {
            return Outcome.Bad(ProblemCode.NotADate, trimmed);
        }

        if (offset is { } from && zone is not null)
        {
            return Value.Of(TimeZoneInfo.ConvertTime(new DateTimeOffset(date, from), zone).DateTime);
        }

        // midnight in London is how programs write a day without a time
        zoneIgnored = offset == TimeSpan.Zero && date.TimeOfDay != TimeSpan.Zero;
        return Value.Of(date);
    }

    /// <summary>The day behind a number: 46388 the way Excel counts, or 20270101.</summary>
    internal static DateTime? FromNumber(decimal number) =>
        FromSerial(number) ?? (decimal.IsInteger(number) && number is >= 10_000_000 and < 100_000_000 && TryRead(Decimals.ToText(number), DateStyle.DayFirst, out var date, out _) ? date : null);

    public static DateEvidence Evidence(string text)
    {
        var trimmed = text.Trim();
        // a bare number may be a date in a column of dates, but it does not make one
        if (trimmed.Length is < 6 or > 40 || long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return DateEvidence.None;
        }

        var dayFirst = TryRead(trimmed, DateStyle.DayFirst, out var asDayFirst, out _);
        var monthFirst = TryRead(trimmed, DateStyle.MonthFirst, out var asMonthFirst, out _);
        return (dayFirst, monthFirst) switch
        {
            (false, false) => DateEvidence.None,
            (true, false) => DateEvidence.DayFirst,
            (false, true) => DateEvidence.MonthFirst,
            _ => asDayFirst == asMonthFirst ? DateEvidence.Plain : DateEvidence.Either,
        };
    }

    /// <summary>The day behind a number of Excel, or null when the number is no plausible day.</summary>
    public static DateTime? FromSerial(decimal serial) =>
        serial is >= FirstSerial and <= LastSerial
            ? new DateTime(1899, 12, 30).AddSeconds((double)Math.Round(serial * 86_400m))
            : null;

    private static bool TryRead(string text, DateStyle style, out DateTime date, out TimeSpan? offset)
    {
        date = default;
        offset = null;
        if (text.Length > 40)
        {
            return false;
        }

        if (Serial().IsMatch(text))
        {
            var day = FromSerial(decimal.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture));
            date = day ?? default;
            return day is not null;
        }

        var match = YearInFront().Match(text);
        var ordered = match.Success;
        if (!ordered)
        {
            match = YearBehind().Match(text);
        }

        if (!match.Success)
        {
            return false;
        }

        int Part(string name) => match.Groups[name].Success ? int.Parse(match.Groups[name].ValueSpan, CultureInfo.InvariantCulture) : 0;

        int year = Part("y"), first = Part("a"), second = Part("b");
        // points are only used by people who put the day first
        var monthFirst = ordered || (style == DateStyle.MonthFirst && match.Groups["s"].ValueSpan[0] != '.');
        var (month, dayOfMonth) = monthFirst ? (first, second) : (second, first);
        if (match.Groups["y"].Length == 2)
        {
            // 31.12.99 is how people say "without an end"
            year += year < 50 || (year, month, dayOfMonth) is (99, 12, 31) ? 2000 : 1900;
        }

        int hour = Part("h"), minute = Part("m"), seconds = Part("sec");
        if (month is < 1 or > 12 || year is < 1 or > 9999 || dayOfMonth < 1 || dayOfMonth > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || seconds > 59)
        {
            return false;
        }

        date = new DateTime(year, month, dayOfMonth, hour, minute, seconds);
        if (match.Groups["z"] is { Success: true, ValueSpan: var zone } && year is > 1 and < 9999)
        {
            offset = zone is "Z" ? TimeSpan.Zero : new TimeSpan(int.Parse(zone[1..3], CultureInfo.InvariantCulture), int.Parse(zone[^2..], CultureInfo.InvariantCulture), 0);
            if (offset > TimeSpan.FromHours(14))
            {
                return false;
            }

            offset = zone[0] == '-' ? -offset : offset;
        }

        return true;
    }

    private const string Time = @"(?:(?:T|,?\s+)(?<h>[0-9]{1,2}):(?<m>[0-9]{2})(?::(?<sec>[0-9]{2})(?:[.,][0-9]+)?)?(?:\s*(?:(?<z>Z|[+\-][0-9]{2}:?[0-9]{2})|Uhr))?)?$";

    [GeneratedRegex(@"^[0-9]{5}(?:[.,][0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Serial();

    [GeneratedRegex(@"^(?<y>[0-9]{4})(?:(?<s>[\-/.])(?<a>[0-9]{1,2})\k<s>(?<b>[0-9]{1,2})|(?<a>[0-9]{2})(?<b>[0-9]{2}))" + Time, RegexOptions.CultureInvariant)]
    private static partial Regex YearInFront();

    [GeneratedRegex(@"^(?<a>[0-9]{1,2})(?<s>[./\-])(?<b>[0-9]{1,2})\k<s>(?<y>[0-9]{4}|[0-9]{2})" + Time, RegexOptions.CultureInvariant)]
    private static partial Regex YearBehind();
}
