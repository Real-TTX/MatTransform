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

    /// <summary>The step as it is stored.</summary>
    /// <param name="type">The type of the field it belongs to; nothing for a step that runs for many fields. There only a number is touched that would mean another one.</param>
    public static Step Store(Step step, FieldType? type, string language) => Change(step, text => type switch
    {
        null => MeansOther(text, language) ? Number(text, language) : text,
        FieldType.Date or FieldType.DateTime => Date(text, language),
        { } known when IsNumber(known) => Number(text, language),
        _ => text,
    });

    /// <summary>The step as the person reads it.</summary>
    /// <inheritdoc cref="Store" path="/param"/>
    public static Step Show(Step step, FieldType? type, string language) => Change(step, text =>
        (type is { } known ? IsNumber(known) : MeansOther(text, language)) ? ShowNumber(text, language) : text);

    public static bool IsNumber(FieldType type) => type is FieldType.WholeNumber or FieldType.Number or FieldType.Money;

    /// <summary>The person would read it as another number than the engine does.</summary>
    private static bool MeansOther(string text, string language) => language == Languages.English &&
        Read(text, NumberStyle.German) is { } german && Read(text, NumberStyle.English) is { } english && german != english;

    private static Step Change(Step step, Func<string, string> change) => step switch
    {
        WhenEmpty x => x with { Text = change(x.Text) },
        FixedValue x => x with { Text = change(x.Text) },
        Translate x => x with { Words = [.. x.Words.Select(word => word with { To = change(word.To) })] },
        _ => step,
    };

    /// <summary>A number as the engine understands it. What is none stays as it is.</summary>
    public static string Number(string text, string language) =>
        CleanText.Line(text) is { } line && Read(line, language == Languages.English ? NumberStyle.English : NumberStyle.German) is { } number ? EngineText.Number(Languages.German, number)! : text;

    /// <summary>Nothing for a word, and nothing for a text without anything in it.</summary>
    private static decimal? Read(string text, NumberStyle first) => NumberReader.ReadTyped(text, first) is { Problem: null, Value: { IsBlank: false } value } ? value.Number : null;

    /// <summary>A number the way the person writes it.</summary>
    public static string ShowNumber(string text, string language) => Read(text, NumberStyle.German) is { } number ? EngineText.Number(language, number)! : text;

    /// <summary>Written in the way only English people do: 12/31/2027.</summary>
    public static bool IsDate(string text, string language) => Date(text, language) != text;

    /// <summary>A day as the engine understands it. What is none stays as it is.</summary>
    public static string Date(string text, string language) =>
        language == Languages.English && DateTime.TryParseExact(text.Trim(), EnglishDates, CultureInfo.GetCultureInfo(language), DateTimeStyles.None, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : text;
}
