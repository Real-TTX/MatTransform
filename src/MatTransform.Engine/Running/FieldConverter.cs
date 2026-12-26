using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Running;

/// <summary>The last step of every field: the value takes the type of the field, or it is a problem. Nothing is bent to fit.</summary>
internal static class FieldConverter
{
    public static Outcome Convert(TargetField field, Value value, StepContext context)
    {
        if (value.IsBlank)
        {
            return field.Required ? Outcome.Bad(ProblemCode.Missing) : Value.Empty;
        }

        if (value.Kind == ValueKind.Error)
        {
            return Settings.ToNumber(value, context);
        }

        var outcome = field.Type switch
        {
            // a number in a text field stays one, so that the output can write it the way the user wants numbers
            FieldType.Text => value,
            FieldType.Gtin => Gtin.Read(value),
            FieldType.YesNo => YesNoReader.Read(value, context.Typed ? NumberStyle.German : context.Style.Numbers),
            FieldType.Date or FieldType.DateTime => Date(field, value, context),
            _ => Number(field, value, context),
        };
        return context.Hint is not null && outcome.Problem is not { Blocks: true } ? outcome with { Problem = context.Hint } : outcome;
    }

    private static Outcome Date(TargetField field, Value value, StepContext context)
    {
        var date = context.ReadDate(value);
        return date.Problem is null && field.Type == FieldType.Date ? Value.Of(date.Value.Date.Date) : date;
    }

    private static Outcome Number(TargetField field, Value value, StepContext context)
    {
        var read = Settings.ToNumber(value, context);
        if (read.Problem is not null)
        {
            return read;
        }

        var exact = read.Value.Number;
        var number = field.Type == FieldType.Money ? Decimals.Round(exact, 2) : exact;
        if (field.Type == FieldType.WholeNumber && !decimal.IsInteger(number))
        {
            return Outcome.Bad(ProblemCode.NotWhole, Decimals.ToText(number));
        }

        if (number == 0 && exact != 0)
        {
            return Outcome.Bad(ProblemCode.RoundsToZero, Decimals.ToText(exact));
        }

        if (number < field.Minimum)
        {
            return new Problem(ProblemCode.BelowMinimum, Decimals.ToText(number), field.Minimum);
        }

        if (number > field.Maximum)
        {
            return new Problem(ProblemCode.AboveMaximum, Decimals.ToText(number), field.Maximum);
        }

        return new Outcome(Value.Of(number), number != exact && !context.Calculated ? new Problem(ProblemCode.Rounded, Decimals.ToText(exact)) : null);
    }
}
