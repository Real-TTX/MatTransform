using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>Numbers for the steps and the fields that calculate.</summary>
internal static class Settings
{
    public static Outcome ToNumber(Value value, StepContext context) => value.Kind switch
    {
        ValueKind.Number => value,

        // a "false" in a column of prices is no price of nothing
        ValueKind.YesNo when context.YesNoWanted => Value.Of(value.YesNo ? 1m : 0m),
        ValueKind.Date or ValueKind.YesNo => Outcome.Bad(ProblemCode.NotANumber, value.AsText()),
        ValueKind.Error when value == FillFromAbove.Unknown => Outcome.Bad(ProblemCode.UnknownAbove),
        ValueKind.Error => Outcome.Bad(value.AsText().TrimStart()[0] switch { '=' => ProblemCode.NotCalculated, '{' or '[' or '<' => ProblemCode.ValuesInside, _ => ProblemCode.CellError }, value.AsText()),
        _ => value.NumberBehind is { } number ? Value.Of(number) : context.ReadNumber(value.AsText()),
    };
}
