using System.Globalization;

namespace MatTransform.Web.Infrastructure;

/// <summary>The texts and dates of a page in the language of the request: <c>@T["Login.Title"]</c>, <c>@T.Ago(line.LastSeenAt)</c>.</summary>
public sealed class PageTexts
{
    public string this[string key, params object?[] values] => Get(key, values);

    public static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public static string Get(string key, params object?[] values) => TextCatalog.Get(Language, key, values);

    /// <summary>Like "Samstag, 26. Dezember 2026".</summary>
    public string Day(DateTime local) => local.ToString(Language == Languages.German ? "dddd, d. MMMM yyyy" : "dddd, MMMM d, yyyy", CultureInfo.CurrentUICulture);

    /// <summary>A number with its word: the key ends in <c>.One</c> for a single one.</summary>
    public string Count(int number, string key) => Get(number == 1 ? key + ".One" : key, UiHtml.Number(number));

    /// <summary>A day in a sentence or a list, like "Heute" or "2. Jan. 2027".</summary>
    public string Date(DateTime time) => UiDates.DayHeading(time);

    /// <summary>With the time, like "Heute, 08:12".</summary>
    public string At(DateTime time) => $"{UiDates.DayHeading(time)}, {UiDates.Local(time).ToString("HH:mm", CultureInfo.InvariantCulture)}";

    /// <summary>How long ago.</summary>
    public string Ago(DateTime time) => UiDates.Ago(time);
}
