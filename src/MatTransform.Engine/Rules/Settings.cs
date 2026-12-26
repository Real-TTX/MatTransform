using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>Values the user typed into a step or a condition. Here 12,50 and 12.50 are both fine; only 1.234 is German, one thousand two hundred and thirty-four.</summary>
internal static class Settings
{
    public static Outcome ReadNumber(string text)
    {
        var german = NumberReader.Read(text, NumberStyle.German);
        return german.Problem?.Code == ProblemCode.EnglishNumber ? NumberReader.Read(text, NumberStyle.English) : german;
    }

    public static Outcome ToNumber(Value value, StepContext context) => value.Kind switch
    {
        ValueKind.Number => value,

        // a "false" in a column of prices is no price of nothing
        ValueKind.YesNo when context.YesNoWanted => Value.Of(value.YesNo ? 1m : 0m),
        ValueKind.Date or ValueKind.YesNo => Outcome.Bad(ProblemCode.NotANumber, value.AsText()),
        ValueKind.Error when value == FillFromAbove.Unknown => Outcome.Bad(ProblemCode.UnknownAbove),
        ValueKind.Error => Outcome.Bad(value.AsText().StartsWith('=') ? ProblemCode.NotCalculated : ProblemCode.CellError, value.AsText()),
        _ => value.NumberBehind is { } number ? Value.Of(number) : context.ReadNumber(value.AsText()),
    };
}
