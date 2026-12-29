using System.Globalization;
using MatTransform.Engine.Reading;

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
    public string Count(int number, string key) => CountOf(number, key);

    public static string CountOf(int number, string key) => Get(number == 1 ? key + ".One" : key, UiHtml.Number(number));

    /// <summary>What has become of the rows, like "42 Zeilen: 6 durch Regeln weggelassen, 2 mit Fehler".</summary>
    public string Rows(int read, int dropped, int heldBack)
    {
        var parts = string.Join(", ", new[] { dropped > 0 ? Count(dropped, "Rows.LeftOut") : null, heldBack > 0 ? Count(heldBack, "Rows.Wrong") : null }.OfType<string>());
        return parts.Length == 0 ? Count(read, "Deliveries.Rows") : $"{Count(read, "Deliveries.Rows")}: {parts}";
    }

    /// <summary>Names in a sentence, like "Webshop und Kasse".</summary>
    public string And(IReadOnlyList<string> names) => names is null or { Count: < 2 } ? string.Join("", names ?? []) : Get("Text.And", string.Join(", ", names.SkipLast(1)), names[^1]);

    /// <summary>How large a list is, like "8.211 Zeilen, 24 Spalten".</summary>
    public string Size(int? rows, int? columns) => $"{CountOf(rows ?? 0, "Deliveries.Rows")}, {CountOf(columns ?? 0, "Deliveries.Columns")}";

    /// <summary>The name of a column. One that has none in the file got its name from the engine.</summary>
    public string Column(string name) => ColumnOf(name);

    public static string ColumnOf(string name) => MadeUpName.Of(name) is { } made ? Get(made.InHeadings ? "Delivery.Column.Unnamed" : "Delivery.Column.Number", made.Number) : name;

    /// <summary>A day in a sentence or a list, like "Heute" or "2. Jan. 2027".</summary>
    public string Date(DateTime time) => UiDates.DayHeading(time);

    /// <summary>With the time, like "Heute, 08:12".</summary>
    public string At(DateTime time) => TimeOf(time);

    public static string TimeOf(DateTime time) => $"{UiDates.DayHeading(time)}, {UiDates.Local(time).ToString("HH:mm", CultureInfo.InvariantCulture)}";

    /// <summary>The same inside of a sentence, like "heute, 08:12" or "am 2. Jan. 2027, 08:12".</summary>
    public string When(DateTime time)
    {
        var at = At(time);
        return IsNear(time) ? char.ToLowerInvariant(at[0]) + at[1..] : Get("Date.On", at);
    }

    /// <summary>Since when something is there: "von heute, 08:12" or "vom 2. Jan. 2027, 08:12".</summary>
    public string From(DateTime time) => IsNear(time) ? Get("Date.From.Near", When(time)) : Get("Date.From", At(time));

    /// <summary>Today or yesterday.</summary>
    private static bool IsNear(DateTime time) => UiDates.Today.DayNumber - DateOnly.FromDateTime(UiDates.Local(time)).DayNumber is 0 or 1;

    /// <summary>Who has made a version. A backup does not say it.</summary>
    public string By(string author) => AuthorOf(author);

    public static string AuthorOf(string author) => string.IsNullOrEmpty(author) ? Get("Profiles.FromBackup") : author;

    /// <summary>How long ago.</summary>
    public string Ago(DateTime time) => UiDates.Ago(time);
}
