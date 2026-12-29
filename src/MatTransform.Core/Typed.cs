using System.Text.Json;
using MatTransform.Core.Documents;
using MatTransform.Engine.Values;

namespace MatTransform.Core;

/// <summary>Reads what was typed into a form. What does not fit is a message at its field.</summary>
public static class Typed
{
    /// <summary>A name that has to be there.</summary>
    /// <param name="missing">What to say when there is none.</param>
    /// <exception cref="RuleException">There is none, or it is too long.</exception>
    public static string Name(string? typed, string missing = "Rule.NameMissing", string field = "Name") => Line(typed, Limits.Name, field) ?? throw new RuleException(missing, field);

    /// <summary>A text of one line without blanks at its ends, or nothing.</summary>
    /// <exception cref="RuleException">It is too long.</exception>
    public static string? Line(string? typed, int most, string field) => CleanText.Line(typed) is { } text ? Demand(text, most, field) : null;

    /// <summary>The same for several lines.</summary>
    /// <exception cref="RuleException">It is too long.</exception>
    public static string? Lines(string? typed, int most, string field) => CleanText.Lines(typed) is { } text ? Demand(text, most, field) : null;

    /// <summary>A text whose blanks count, for example the one between two columns. An empty one when there is nothing.</summary>
    /// <exception cref="RuleException">It is too long.</exception>
    public static string Exactly(string? typed, string field, int most = Limits.Text) => Demand(CleanText.Of(typed ?? ""), most, field);

    /// <summary>A number, written the German or the English way. Nothing when the field is empty.</summary>
    /// <param name="language">The one of the person: 1.125 is little in English and much in German.</param>
    /// <exception cref="RuleException">It is no number.</exception>
    public static decimal? Number(string? typed, string field, string language)
    {
        if (CleanText.Line(typed) is not { } text)
        {
            return null;
        }

        var read = NumberReader.ReadTyped(text, language == Languages.English ? NumberStyle.English : NumberStyle.German);
        return read.Problem is null ? read.Value.Number : throw new RuleException("Rule.NotANumber", field, CleanText.Cut(text, 40));
    }

    /// <summary>A document that is about to be stored.</summary>
    /// <exception cref="RuleException">It is too large.</exception>
    public static void Demand<T>(T document)
    {
        if (JsonSerializer.SerializeToUtf8Bytes(document, EngineJson.Options).Length > Limits.Document)
        {
            throw new RuleException("Rule.TooLarge");
        }
    }

    private static string Demand(string text, int most, string field) => text.Length <= most ? text : throw new RuleException("Rule.TooLong", field, most);
}
