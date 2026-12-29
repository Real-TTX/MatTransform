using System.Globalization;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>Takes away blanks at both ends and makes one blank of several.</summary>
public sealed record TidySpaces : TextStep
{
    private protected override string Change(string text, StepContext context) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Takes a text away wherever it stands, for example "€". A point or a comma in front of the cents stays, so that 14.90 never becomes 1490.</summary>
public sealed record RemoveText(string Text) : TextStep
{
    private protected override string Change(string text, StepContext context) =>
        Text.Length == 0 || context.IsDecimalSign(Text, text) == true ? text : text.Replace(Text, string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
}

public enum Side
{
    Start,
    End,
}

/// <summary>Cuts off a number of characters.</summary>
public sealed record CutOff(Side Side, int Count) : TextStep
{
    private protected override string Change(string text, StepContext context)
    {
        if (Count <= 0 || Count >= text.Length)
        {
            return Count <= 0 ? text : string.Empty;
        }

        // an emoji counts two, and half of one is no character
        var at = Side == Side.Start ? Count : text.Length - Count;
        var split = char.IsLowSurrogate(text[at]) && char.IsHighSurrogate(text[at - 1]);
        return Side == Side.Start ? text[(split ? at + 1 : at)..] : text[..(split ? at - 1 : at)];
    }
}

/// <summary>F-4410 becomes 4410.</summary>
public sealed record DigitsOnly : TextStep
{
    private protected override string Change(string text, StepContext context) => string.Concat(text.Where(char.IsAsciiDigit));
}

/// <summary>
/// Capital and small letters count: a "Kg" is not a "kg". Who replaces the comma of a German column by a point writes its numbers the English way from there on, 1,250 is 1.250 then.
/// The other direction corrects a column that was taken for the wrong one. But no number becomes another one: the sign in front of the cents is not replaced by nothing, and the
/// one between groups not by the one in front of cents, so 1,250.00 stays what it is.
/// </summary>
public sealed record ReplaceText(string Find, string With) : TextStep
{
    private protected override string Change(string text, StepContext context) =>
        Find.Length == 0 || (With, context.IsDecimalSign(Find, text)) is ("", true) or ("." or ",", false) ? text : text.Replace(Find, With, StringComparison.Ordinal);

    private protected override void Changed(StepContext context)
    {
        if ((Find, With, context.Style.Numbers) is (",", ".", NumberStyle.German) or (".", ",", NumberStyle.English))
        {
            context.WriteNumbers(With == "." ? NumberStyle.English : NumberStyle.German);
        }
    }
}

public enum LetterCase
{
    Upper,
    Lower,

    /// <summary>The first letter is a capital, the rest is small.</summary>
    FirstUpper,
}

public sealed record ChangeCase(LetterCase Case) : TextStep
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private protected override string Change(string text, StepContext context) => Case switch
    {
        LetterCase.Upper => text.ToUpper(German),
        LetterCase.Lower => text.ToLower(German),
        _ => text.Length == 0 ? text : string.Concat(text[..1].ToUpper(German), text[1..].ToLower(German)),
    };
}

/// <summary>Puts a text in front of the value. An empty value stays empty.</summary>
public sealed record PutInFront(string Text) : Step
{
    private protected override Outcome Apply(Value value, StepContext context) => value.IsBlank || value.Kind == ValueKind.Error ? value : Value.Of(Text + context.Write(value));
}

/// <summary>Puts another column behind the value. When one of the two is empty the other one stands alone, without the separator.</summary>
public sealed record AppendColumn(string Column, string Separator) : Step
{
    private protected override Outcome Apply(Value value, StepContext context)
    {
        if (value.Kind == ValueKind.Error || context.Column(Column) is not { Value.IsBlank: false } other)
        {
            return value;
        }

        return value.IsBlank || other.Value.Kind == ValueKind.Error ? context.TakeFrom(other) : context.Join(value, Separator, other);
    }
}

/// <summary>A word and what stands in its place.</summary>
public sealed record WordPair(string From, string To);

/// <summary>
/// Replaces whole values: FALKNER and falkner become Falkner, and 12,5 is also found as 12.50. A word with the same digits wins, 1,10 is rather 1.10 than 1.1, then the first one.
/// All other values stay.
/// </summary>
public sealed record Translate(IReadOnlyList<WordPair> Words) : Step
{
    private protected override Outcome Apply(Value value, StepContext context)
    {
        if (value.IsBlank)
        {
            return value;
        }

        var fitting = Words.Where(word => context.IsSame(value, word.From)).ToList();
        var digits = Digits(value.AsText());
        return (fitting.Find(word => Digits(word.From) == digits) ?? fitting.FirstOrDefault()) is { } found ? context.TakeTyped(found.To) : value;
    }

    private static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));
}
