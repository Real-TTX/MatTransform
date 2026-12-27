using System.Globalization;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Profiles;

/// <summary>
/// A value typed into a step of a field: "when empty, then 1.125". The engine reads what people type the German way first, so 1.125 from an English person would become more than a
/// thousand. It is stored so that it means only one thing, and shown the way each person writes.
/// </summary>
public static class TypedValue
{
    private static readonly string[] EnglishDates = ["M/d/yyyy", "M/d/yy"];

    /// <summary>The step as it is stored.</summary>
    public static Step Store(Step step, FieldType type, string language) => Change(step, text => IsNumber(type) ? Number(text, language) : type is FieldType.Date or FieldType.DateTime ? Date(text, language) : text);

    /// <summary>The step as the person reads it.</summary>
    public static Step Show(Step step, FieldType type, string language) =>
        Change(step, text => IsNumber(type) && NumberReader.ReadTyped(text) is { Problem: null } read ? EngineText.Number(language, read.Value.Number)! : text);

    public static bool IsNumber(FieldType type) => type is FieldType.WholeNumber or FieldType.Number or FieldType.Money;

    private static Step Change(Step step, Func<string, string> change) => step switch
    {
        WhenEmpty x => x with { Text = change(x.Text) },
        FixedValue x => x with { Text = change(x.Text) },
        Translate x => x with { Words = [.. x.Words.Select(word => word with { To = change(word.To) })] },
        _ => step,
    };

    private static string Number(string text, string language) =>
        CleanText.Line(text) is { } line && NumberReader.ReadTyped(line, language == Languages.English ? NumberStyle.English : NumberStyle.German) is { Problem: null } read
            ? EngineText.Number(Languages.German, read.Value.Number)!
            : text;

    private static string Date(string text, string language) =>
        language == Languages.English && DateTime.TryParseExact(text.Trim(), EnglishDates, CultureInfo.GetCultureInfo(language), DateTimeStyles.None, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : text;
}
