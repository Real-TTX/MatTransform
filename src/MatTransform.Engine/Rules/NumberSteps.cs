using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>Reads a number that is written in one certain way, whatever the rest of the column looks like.</summary>
public sealed record ReadNumber(NumberStyle Style) : Step
{
    private protected override Outcome Apply(Value value, StepContext context) =>
        value.NumberBehind is { } number ? Value.Of(number) : value.Kind == ValueKind.Text ? NumberReader.Read(value.AsText(), Style) : value;
}

/// <summary>
/// Takes the first number out of a text: 10 out of "10 Stk.". "10 500 ml" is a problem, because it may be one number or two. The unit is gone after that, so a price
/// in another currency or for another number of pieces than the rest of the column has the hint <see cref="ProblemCode.OtherUnit"/>.
/// </summary>
public sealed record FirstNumber : Step
{
    private protected override Outcome Apply(Value value, StepContext context)
    {
        if (value.Kind != ValueKind.Text || value.IsBlank)
        {
            return value;
        }

        if (value.NumberBehind is { } behind)
        {
            return Value.Of(behind);
        }

        var text = value.AsText();
        var found = NumberInText.Find(text);
        if (found is not { Unclear: false } number)
        {
            return Outcome.Bad(found is null ? ProblemCode.NotANumber : ProblemCode.NumberUnclear, text.Trim());
        }

        if (context.IsOtherUnit(number))
        {
            context.Hint(ProblemCode.OtherUnit, text);
        }

        return context.ReadNumber(number.Number);
    }
}

public enum Calculation
{
    Times,
    DividedBy,
    PlusPercent,
}

public sealed record Calculate(Calculation Calculation, decimal By) : NumberStep
{
    // enough for every weight and price, and a third does not become 28 digits long
    private const int Places = 10;

    private protected override Outcome Change(decimal number, StepContext context)
    {
        if (Calculation == Calculation.DividedBy && By == 0)
        {
            return Outcome.Bad(ProblemCode.DivideByZero, Decimals.ToText(number));
        }

        try
        {
            var result = Decimals.Round(
                Calculation switch
                {
                    Calculation.Times => number * By,
                    Calculation.DividedBy => number / By,
                    _ => number * (1 + (By / 100)),
                },
                Places);
            context.Calculated |= result != number;
            return Value.Of(result);
        }
        catch (OverflowException)
        {
            return Outcome.Bad(ProblemCode.NumberTooBig, Decimals.ToText(number));
        }
    }
}

/// <summary>Rounds; exactly half goes away from zero.</summary>
public sealed record RoundTo(int Places) : NumberStep
{
    private protected override Outcome Change(decimal number, StepContext context)
    {
        var rounded = Decimals.Round(number, Math.Clamp(Places, 0, 10));
        context.RoundedAway = rounded == 0 && number != 0 ? number : context.RoundedAway;
        context.Calculated |= Places <= 2;
        return Value.Of(rounded);
    }
}

/// <summary>A smaller number becomes the minimum, a bigger one the maximum. Null for no limit on that side.</summary>
public sealed record KeepBetween(decimal? Minimum = null, decimal? Maximum = null) : NumberStep
{
    private protected override Outcome Change(decimal number, StepContext context) => Value.Of(number < Minimum ? Minimum.Value : number > Maximum ? Maximum.Value : number);
}

/// <summary>Reads a date that is written in one certain way. 2026-04-05 and the numbers of Excel are always understood.</summary>
public sealed record ReadDate(DateStyle Style) : Step
{
    private protected override Outcome Apply(Value value, StepContext context) => value.IsBlank || value.Kind == ValueKind.Error ? value : context.ReadDate(value, Style);
}

/// <summary>Ja, wahr, x and numbers above zero are a yes.</summary>
public sealed record ReadYesNo : Step
{
    private protected override Outcome Apply(Value value, StepContext context)
    {
        if (value.Kind == ValueKind.Error)
        {
            return value;
        }

        context.YesNoWanted = true;
        return YesNoReader.Read(value, context.Written.Numbers);
    }
}
