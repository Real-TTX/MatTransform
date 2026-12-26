using System.Globalization;

namespace MatTransform.Web.Infrastructure;

/// <summary>The texts and dates of a page in the language of the request: <c>@T["Login.Title"]</c>, <c>@T.Ago(line.LastSeenAt)</c>.</summary>
public sealed class PageTexts
{
    public string this[string key, params object?[] values] => Get(key, values);

    public static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public static string Get(string key, params object?[] values) => TextCatalog.Get(Language, key, values);

    /// <summary>Like "Samstag, 26. Dezember 2026".</summary>
    public string Day(DateTime local) => local.ToString(Language == Languages.German ? "dddd, d. MMMM yyyy" : "dddd, d MMMM yyyy", CultureInfo.CurrentUICulture);

    /// <summary>How long ago.</summary>
    public string Ago(DateTime time) => UiDates.Ago(time);
}
