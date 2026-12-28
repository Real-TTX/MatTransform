using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Running;

/// <summary>A filled field.</summary>
/// <param name="Problems">An error alone, or all hints: first those about the value from the file, then those about the type.</param>
/// <param name="Style">How the value writes numbers and dates when it is still a text.</param>
internal readonly record struct FieldValue(Value Value, IReadOnlyList<Problem> Problems, ColumnStyle Style);

/// <summary>The last step of every field: the value takes the type of the field, or it is a problem. Nothing is bent to fit.</summary>
internal static class FieldConverter
{
    public static FieldValue Convert(TargetField field, Value value, StepContext context)
    {
        var (read, problem) = Read(field, value, context);
        IReadOnlyList<Problem> hints = value.IsBlank ? [] : context.Hints;
        return new FieldValue(read, problem is null ? hints : problem.Blocks ? [problem] : [.. hints, problem], context.Written);
    }

    private static Outcome Read(TargetField field, Value value, StepContext context)
    {
        if (value.IsBlank)
        {
            return field.Required ? Outcome.Bad(ProblemCode.Missing) : Value.Empty;
        }

        if (value.Kind == ValueKind.Error)
        {
            return Settings.ToNumber(value, context);
        }

        return field.Type switch
        {
            // a number in a text field stays one, so that the output can write it the way the user wants numbers
            FieldType.Text => new Outcome(value, value.Kind == ValueKind.Text && value.AsText() is var text && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])) ? new Problem(ProblemCode.SpacesAround, text) : null),
            FieldType.Gtin => Gtin.Read(value),
            FieldType.YesNo => YesNoReader.Read(value, context.Written.Numbers),
            FieldType.Date or FieldType.DateTime => context.ReadDate(value),
            _ => Number(field, value, context),
        };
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

        // a step that rounds may have made the price disappear before
        if (field.Type == FieldType.Money && number == 0 && (exact != 0 ? exact : context.RoundedAway) is { } lost)
        {
            return Outcome.Bad(ProblemCode.RoundsToZero, Decimals.ToText(lost));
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
