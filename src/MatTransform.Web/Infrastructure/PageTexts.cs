using System.Globalization;
using System.Text.RegularExpressions;

namespace MatTransform.Web.Infrastructure;

/// <summary>The texts and dates of a page in the language of the request: <c>@T["Login.Title"]</c>, <c>@T.Ago(line.LastSeenAt)</c>.</summary>
public sealed partial class PageTexts
{
    public string this[string key, params object?[] values] => Get(key, values);

    public static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public static string Get(string key, params object?[] values) => TextCatalog.Get(Language, key, values);

    /// <summary>Like "Samstag, 26. Dezember 2026".</summary>
    public string Day(DateTime local) => local.ToString(Language == Languages.German ? "dddd, d. MMMM yyyy" : "dddd, MMMM d, yyyy", CultureInfo.CurrentUICulture);

    /// <summary>A number with its word: the key ends in <c>.One</c> for a single one.</summary>
    public string Count(int number, string key) => CountOf(number, key);

    public static string CountOf(int number, string key) => Get(number == 1 ? key + ".One" : key, UiHtml.Number(number));

    /// <summary>How large a list is, like "8.211 Zeilen, 24 Spalten".</summary>
    public string Size(int? rows, int? columns) => $"{CountOf(rows ?? 0, "Deliveries.Rows")}, {CountOf(columns ?? 0, "Deliveries.Columns")}";

    /// <summary>The name of a column. One that has none in the file got its name from the engine.</summary>
    public string Column(string name) => ColumnOf(name);

    public static string ColumnOf(string name) => Unnamed().Match(name) is { Success: true } made
        ? made.Groups[1].Value == "Column " ? Get("Delivery.Column.Number", made.Groups[2].Value) : Get("Delivery.Column.Unnamed", made.Groups[2].Value)
        : name;

    /// <summary>A day in a sentence or a list, like "Heute" or "2. Jan. 2027".</summary>
    public string Date(DateTime time) => UiDates.DayHeading(time);

    /// <summary>With the time, like "Heute, 08:12".</summary>
    public string At(DateTime time) => $"{UiDates.DayHeading(time)}, {UiDates.Local(time).ToString("HH:mm", CultureInfo.InvariantCulture)}";

    /// <summary>The same inside of a sentence, like "heute, 08:12" or "am 2. Jan. 2027, 08:12".</summary>
    public string When(DateTime time)
    {
        var at = At(time);
        return UiDates.Today.DayNumber - DateOnly.FromDateTime(UiDates.Local(time)).DayNumber is 0 or 1 ? char.ToLowerInvariant(at[0]) + at[1..] : Get("Date.On", at);
    }

    /// <summary>How long ago.</summary>
    public string Ago(DateTime time) => UiDates.Ago(time);

    [GeneratedRegex("^(Column |Empty)([0-9]+)$")]
    private static partial Regex Unnamed();
}
