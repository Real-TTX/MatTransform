using System.Globalization;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Profiles;

/// <summary>
/// A value typed into a step: "when empty, then 1.125". The engine reads what people type the German way first, so 1.125 from an English person would become more than a thousand. It is
/// stored so that it means only one thing, and shown the way each person writes. What is stored already keeps its meaning.
/// </summary>
public static class TypedValue
{
    private static readonly string[] EnglishDates = ["M/d/yyyy", "M/d/yy"];

    /// <summary>The step as it is stored. What it compares the cells with is read like the value of a condition, whatever the field is.</summary>
    /// <param name="type">The type of the field it belongs to; nothing for a step that runs for many fields. There only a number is touched that would mean another one.</param>
    public static Step Store(Step step, FieldType? type, string language) => Change(step, text => type switch
    {
        null => Plain(text, language),
        FieldType.Date or FieldType.DateTime => Date(text, language),
        { } known when IsNumber(known) => Number(text, language),
        _ => text,
    }, text => Compared(text, language));

    /// <summary>The step as the person reads it.</summary>
    /// <inheritdoc cref="Store" path="/param"/>
    public static Step Show(Step step, FieldType? type, string language) => Change(step, text =>
        type is not { } known ? ShowPlain(text, language) : IsNumber(known) ? ShowNumber(text, language) : text, text => ShowPlain(text, language));

    public static bool IsNumber(FieldType type) => type is FieldType.WholeNumber or FieldType.Number or FieldType.Money;

    /// <summary>The person would read it as another number than the engine does.</summary>
    private static bool MeansOther(string text, string language) => language == Languages.English && HasTwoMeanings(text);

    private static bool HasTwoMeanings(string text) => Read(NumberReader.WithoutUnit(text), NumberStyle.German) is { } german && Read(NumberReader.WithoutUnit(text), NumberStyle.English) is { } english && german != english;

    /// <param name="compared">For what stands in the cells already.</param>
    private static Step Change(Step step, Func<string, string> change, Func<string, string> compared) => step switch
    {
        EmptyWhen x => x with { Text = compared(x.Text) },
        WhenEmpty x => x with { Text = change(x.Text) },
        FixedValue x => x with { Text = change(x.Text) },
        Translate x => x with { Words = [.. x.Words.Select(word => new WordPair(compared(word.From), change(word.To)))] },
        _ => step,
    };

    /// <summary>A number as the engine understands it, with its unit when there is one. What is none stays as it is.</summary>
    public static string Number(string text, string language) => CleanText.Line(text) is { } line ? Rewrite(line, StyleOf(language), Languages.German) ?? text : text;

    /// <summary>A text that may be a number or a code. Only a number that the engine would take for another one is touched, so 1.10 and 00042 stay as they were typed.</summary>
    public static string Plain(string text, string language) => MeansOther(text, language) ? Number(text, language) : text;

    /// <summary>The same for what is compared with the cells of the file. There a day is read as well.</summary>
    public static string Compared(string text, string language) => IsDate(text, language) ? Date(text, language) : Plain(text, language);

    /// <summary>What a person has typed, without a sign that means something else to others: 1,250 is 1250. Nothing when it stands there like that already.</summary>
    public static string? ReadAs(string text, string language)
    {
        var line = CleanText.Line(text) ?? "";
        var read = EnglishDate(line, language) is { Day: <= 12 } day ? day.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo(language)) : HasTwoMeanings(line) ? Rewrite(line, StyleOf(language), language) : null;
        return read == line ? null : read;
    }

    private static NumberStyle StyleOf(string language) => language == Languages.English ? NumberStyle.English : NumberStyle.German;

    /// <summary>The number in the text the way another language writes it. Nothing when there is none.</summary>
    private static string? Rewrite(string text, NumberStyle from, string to)
    {
        var written = NumberReader.WithoutUnit(text);
        return Read(written, from) is { } number ? text.Replace(written, EngineText.Number(to, number), StringComparison.Ordinal) : null;
    }

    /// <summary>Nothing for a word, and nothing for a text without anything in it.</summary>
    private static decimal? Read(string text, NumberStyle first) => NumberReader.ReadTyped(text, first) is { Problem: null, Value: { IsBlank: false } value } ? value.Number : null;

    /// <summary>A number the way the person writes it.</summary>
    public static string ShowNumber(string text, string language) => Rewrite(text, NumberStyle.German, language) ?? text;

    /// <summary>The other way of <see cref="Plain"/>.</summary>
    public static string ShowPlain(string text, string language) => MeansOther(text, language) ? ShowNumber(text, language) : text;

    /// <summary>Written in the way only English people do: 12/31/2027.</summary>
    public static bool IsDate(string text, string language) => Date(text, language) != text;

    /// <summary>A day as the engine understands it. What is none stays as it is.</summary>
    public static string Date(string text, string language) => EnglishDate(text, language)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? text;

    private static DateTime? EnglishDate(string text, string language) =>
        language == Languages.English && DateTime.TryParseExact(text.Trim(), EnglishDates, CultureInfo.GetCultureInfo(language), DateTimeStyles.None, out var date) ? date : null;
}
