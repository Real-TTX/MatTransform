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

    /// <summary>The shared steps know nothing but the value.</summary>
    public bool Alone { get; set; }

    /// <summary>A step has asked for yes or no, so 1 and 0 are fine for a number.</summary>
    public bool YesNoWanted { get; set; }

    /// <summary>The number was calculated or rounded by a step. That it has too many places for money is nobody's mistake then.</summary>
    public bool Calculated { get; set; }

    /// <summary>What the user should hear about although the value was read.</summary>
    public Problem? Hint { get; private set; }

    /// <summary>The value and the style of another column, null when the file has no such column.</summary>
    public (Value Value, ColumnStyle Style)? Column(string name) => Alone ? null : column(name);

    /// <summary>From here on the value is the one of another column.</summary>
    public Value TakeFrom((Value Value, ColumnStyle Style) other)
    {
        (Style, Typed, YesNoWanted, Calculated, Hint) = (other.Style, false, false, false, null);
        return other.Value;
    }

    /// <summary>From here on the value is one that the user has typed.</summary>
    public Value TakeTyped(string text)
    {
        (Typed, YesNoWanted, Calculated, Hint) = (true, false, false, null);
        return Value.Of(text);
    }

    public Outcome ReadNumber(string text)
    {
        if (Typed)
        {
            return Settings.ReadNumber(text);
        }

        var read = NumberReader.Read(text, Style.Numbers);
        if (read.Problem is null && Style.NumbersUnsure && NumberReader.Evidence(text) == NumberEvidence.Either)
        {
            Hint ??= new Problem(ProblemCode.NumberUnsure, text.Trim());
        }

        return read;
    }

    /// <param name="fixedStyle">What the user has said about the date.</param>
    public Outcome ReadDate(string text, DateStyle? fixedStyle = null)
    {
        var read = DateReader.Read(text, fixedStyle ?? (Typed ? DateStyle.DayFirst : Style.Dates), zone, out var zoneIgnored);
        if (zoneIgnored)
        {
            Hint ??= new Problem(ProblemCode.TimeZoneIgnored, text.Trim());
        }
        else if (read.Problem is null && fixedStyle is null && !Typed && Style.DatesUnsure && DateReader.Evidence(text) == DateEvidence.Either)
        {
            Hint ??= new Problem(ProblemCode.DateUnsure, text.Trim());
        }

        return read;
    }

    public Outcome ReadDate(Value value, DateStyle? fixedStyle = null) => value.Kind switch
    {
        ValueKind.Date => value,
        ValueKind.Text => ReadDate(value.AsText(), fixedStyle),
        ValueKind.Number when DateReader.FromNumber(value.Number) is { } day => Value.Of(day),
        _ => Outcome.Bad(ProblemCode.NotADate, value.AsText()),
    };

    /// <summary>
    /// The value as a piece of text. A number is written the way the column writes numbers: 12.5 becomes 12,5 in a German one, and is still twelve and a half when it is read again.
    /// </summary>
    public string Text(Value value) => value.Kind == ValueKind.Number && (Typed || Style.Numbers == NumberStyle.German) ? value.AsText().Replace('.', ',') : value.AsText();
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
    /// <summary>Switched off, but still there.</summary>
    public bool Off { get; init; }

    internal abstract Outcome Apply(Value value, StepContext context);
}

/// <summary>A step that works on text. Dates, yes and no, and numbers with decimals stay as they are: cutting a character off 12.5 would make another price of it.</summary>
public abstract record TextStep : Step
{
    internal sealed override Outcome Apply(Value value, StepContext context)
    {
        if (value.Kind != ValueKind.Text && !(value.Kind == ValueKind.Number && decimal.IsInteger(value.Number)))
        {
            return value;
        }

        var text = value.AsText();
        var changed = Change(text);
        return string.Equals(changed, text, StringComparison.Ordinal) ? value : Value.Of(changed);
    }

    protected abstract string Change(string text);
}

/// <summary>A step that works on numbers and reads them first when the value is still text.</summary>
public abstract record NumberStep : Step
{
    internal sealed override Outcome Apply(Value value, StepContext context)
    {
        if (value.IsBlank)
        {
            return value;
        }

        var number = Settings.ToNumber(value, context);
        context.Calculated = true;
        return number.Problem is null ? Change(number.Value.Number) : number;
    }

    protected abstract Outcome Change(decimal number);
}
