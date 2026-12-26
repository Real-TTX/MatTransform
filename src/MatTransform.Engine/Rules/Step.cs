using System.Text.Json.Serialization;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>What a step knows besides the value itself, and what the steps before it have found out.</summary>
internal sealed class StepContext(ColumnStyle style, TimeZoneInfo? zone, Func<string, (Value Value, ColumnStyle Style)?> column)
{
    /// <summary>How the text at hand writes numbers and dates. Changes when a step takes the value from another column.</summary>
    public ColumnStyle Style { get; private set; } = style;

    /// <summary>The value was typed in by the user as part of a step and does not come from the file.</summary>
    public bool Typed { get; private set; }

    /// <summary>How the value writes numbers and dates, wherever it comes from.</summary>
    public ColumnStyle Written => Typed ? ColumnStyle.Default : Style;

    /// <summary>The shared steps know nothing but the value.</summary>
    public bool Alone { get; set; }

    /// <summary>The field wants a day and no time.</summary>
    public bool DayOnly { get; init; }

    /// <summary>The field wants a number.</summary>
    public bool NumberWanted { get; init; }

    /// <summary>A step has asked for yes or no, so 1 and 0 are fine for a number.</summary>
    public bool YesNoWanted { get; set; }

    /// <summary>A step has calculated the number or rounded it to cents. That it had more places than money has is nobody's mistake then.</summary>
    public bool Calculated { get; set; }

    /// <summary>The number that a step has rounded to nothing. For a price that is an error, unless a later step has put something in its place.</summary>
    public decimal? RoundedAway { get; set; }

    /// <summary>What the user should hear about although the value was read. Each code once.</summary>
    public IReadOnlyList<Problem> Hints { get; private set; } = [];

    /// <summary>The value and the style of another column, null when the file has no such column.</summary>
    public (Value Value, ColumnStyle Style)? Column(string name) => Alone ? null : column(name);

    /// <summary>From here on the value is the one of another column.</summary>
    public Value TakeFrom((Value Value, ColumnStyle Style) other)
    {
        (Style, Typed, YesNoWanted, Calculated, RoundedAway, Hints) = (other.Style, false, false, false, null, []);
        return other.Value;
    }

    /// <summary>From here on the value is one that the user has typed.</summary>
    public Value TakeTyped(string text)
    {
        (Typed, YesNoWanted, Calculated, RoundedAway, Hints) = (true, false, false, null, []);
        return Value.Of(text);
    }

    /// <summary>The other column behind the value. Without a digit in front, a minus for example, it is still the number of the other column and written like all numbers there.</summary>
    public Value Join(Value value, string separator, (Value Value, ColumnStyle Style) other)
    {
        var front = Write(value) + separator;
        return Value.Of(front + (front.AsSpan().ContainsAnyInRange('0', '9') ? Text(other.Value) : Write(TakeFrom(other))).Trim());
    }

    /// <summary>From here on the value is a piece of text. How it writes a number is no guess any more when the engine has written it.</summary>
    public string Write(Value value)
    {
        Style = value.Kind == ValueKind.Number ? Style with { NumbersUnsure = false } : Style;
        return Text(value);
    }

    /// <summary>From here on the text writes its numbers in this way.</summary>
    public void WriteNumbers(NumberStyle numbers) => Style = Style with { Numbers = numbers };

    /// <summary>The value is the one the user has typed into a step, whichever way it is read.</summary>
    public bool IsSame(Value value, string with) => Comparer.IsSame(value, with, Style, zone, Typed) == true;

    /// <summary>A price in francs in a column of euros, or one for a hundred pieces. €/m and €/Stk stand side by side in any good list, and a price that says nothing is like the others.</summary>
    public bool IsOtherUnit(NumberInText number) => !Typed && number.IsMoney && Style.UsualPrice is { } usual
        && (number.Currency != usual.Currency || (number.Pieces > 0 && number.Pieces != usual.Pieces));

    /// <summary>
    /// What a point or a comma does in the number of a text: true when it stands in front of the cents, false when it divides groups. Null when it is not in the number, when nothing
    /// proves it, as in a 1.250 all alone, and behind a field that wants no number.
    /// </summary>
    public bool? IsDecimalSign(string sign, string text)
    {
        if (!NumberWanted || sign is not ("." or ",") || NumberInText.Find(text) is not { } found || !found.Number.Contains(sign, StringComparison.Ordinal))
        {
            return null;
        }

        return NumberReader.Evidence(found.Number) switch
        {
            NumberEvidence.German => sign == ",",
            NumberEvidence.English => sign == ".",
            NumberEvidence.Either when !Style.NumbersUnsure => sign == (Style.Numbers == NumberStyle.German ? "," : "."),
            _ => null,
        };
    }

    public void Hint(ProblemCode code, string found)
    {
        if (Hints.All(hint => hint.Code != code))
        {
            Hints = [.. Hints, new Problem(code, found.Trim())];
        }
    }

    public Outcome ReadNumber(string text)
    {
        if (Typed)
        {
            return NumberReader.ReadTyped(text);
        }

        var read = NumberReader.Read(text, Style.Numbers);
        if (read.Problem is null && Style.NumbersUnsure && NumberReader.Evidence(text) == NumberEvidence.Either)
        {
            Hint(ProblemCode.NumberUnsure, text);
        }

        return read;
    }

    /// <param name="fixedStyle">What the user has said about the date.</param>
    public Outcome ReadDate(Value value, DateStyle? fixedStyle = null)
    {
        var read = DateReader.Read(value, fixedStyle ?? Written.Dates, zone, DayOnly, out var zoneIgnored);
        if (zoneIgnored)
        {
            Hint(ProblemCode.TimeZoneIgnored, value.AsText());
        }
        else if (read.Problem is null && value.Kind == ValueKind.Text && fixedStyle is null && !Typed && Style.DatesUnsure && DateReader.Evidence(value.AsText()) == DateEvidence.Either)
        {
            Hint(ProblemCode.DateUnsure, value.AsText());
        }

        return read;
    }

    /// <summary>A number is written the way the column writes numbers: 12.5 becomes 12,5 in a German one, and is still twelve and a half when it is read again.</summary>
    private string Text(Value value) => value.Kind == ValueKind.Number && (Typed || Style.Numbers == NumberStyle.German) ? value.AsText().Replace('.', ',') : value.AsText();
}

/// <summary>One step on the way from the cell to the field. After a problem no further step runs.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "step")]
[JsonDerivedType(typeof(TidySpaces), "tidySpaces")]
[JsonDerivedType(typeof(RemoveText), "removeText")]
[JsonDerivedType(typeof(CutOff), "cutOff")]
[JsonDerivedType(typeof(DigitsOnly), "digitsOnly")]
[JsonDerivedType(typeof(ReplaceText), "replaceText")]
[JsonDerivedType(typeof(ChangeCase), "changeCase")]
[JsonDerivedType(typeof(PutInFront), "putInFront")]
[JsonDerivedType(typeof(AppendColumn), "appendColumn")]
[JsonDerivedType(typeof(Translate), "translate")]
[JsonDerivedType(typeof(ReadNumber), "readNumber")]
[JsonDerivedType(typeof(FirstNumber), "firstNumber")]
[JsonDerivedType(typeof(Calculate), "calculate")]
[JsonDerivedType(typeof(RoundTo), "roundTo")]
[JsonDerivedType(typeof(KeepBetween), "keepBetween")]
[JsonDerivedType(typeof(ReadDate), "readDate")]
[JsonDerivedType(typeof(ReadYesNo), "readYesNo")]
[JsonDerivedType(typeof(EmptyWhen), "emptyWhen")]
[JsonDerivedType(typeof(EmptyWhenGtinWrong), "emptyWhenGtinWrong")]
[JsonDerivedType(typeof(WhenEmpty), "whenEmpty")]
[JsonDerivedType(typeof(WhenEmptyColumn), "whenEmptyColumn")]
[JsonDerivedType(typeof(FixedValue), "fixedValue")]
[JsonDerivedType(typeof(SavedSteps), "savedSteps")]
public abstract record Step
{
    /// <summary>More than any description of an article, and three times what a cell of Excel can hold.</summary>
    private const int LongestText = 100_000;

    /// <summary>Switched off, but still there.</summary>
    public bool Off { get; init; }

    /// <summary>
    /// Applies the step. Two steps that put 500 characters in the place of one make millions out of a word, so a step may not lengthen a text without end. One that comes from the file like
    /// this goes through.
    /// </summary>
    internal Outcome Run(Value value, StepContext context)
    {
        var after = Apply(value, context);
        return after.Value.Kind == ValueKind.Text && after.Value.AsText().Length is > LongestText and var length && length > value.AsText().Length
            ? Outcome.Bad(ProblemCode.TooLong, value.AsText())
            : after;
    }

    private protected abstract Outcome Apply(Value value, StepContext context);
}

/// <summary>A step that works on text. Dates, yes and no, and numbers with decimals stay as they are: cutting a character off 12.5 would make another price of it.</summary>
public abstract record TextStep : Step
{
    private protected sealed override Outcome Apply(Value value, StepContext context)
    {
        if (value.Kind != ValueKind.Text && !(value.Kind == ValueKind.Number && decimal.IsInteger(value.Number)))
        {
            return value;
        }

        var text = value.AsText();
        var changed = Change(text, context);
        if (string.Equals(changed, text, StringComparison.Ordinal))
        {
            return value;
        }

        // 15,5% without its sign is the number of the cell, whatever way the column writes numbers
        if (value.NumberBehind is { } number && changed.Trim() == text.TrimEnd('%'))
        {
            return Value.Of(number);
        }

        Changed(context);
        return Value.Of(changed);
    }

    private protected abstract string Change(string text, StepContext context);

    /// <summary>The text is another one now.</summary>
    private protected virtual void Changed(StepContext context)
    {
    }
}

/// <summary>A step that works on numbers and reads them first when the value is still text.</summary>
public abstract record NumberStep : Step
{
    private protected sealed override Outcome Apply(Value value, StepContext context)
    {
        if (value.IsBlank)
        {
            return value;
        }

        var number = Settings.ToNumber(value, context);
        return number.Problem is null ? Change(number.Value.Number, context) : number;
    }

    private protected abstract Outcome Change(decimal number, StepContext context);
}
