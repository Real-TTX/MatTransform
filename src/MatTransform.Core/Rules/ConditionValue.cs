using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Rules;

/// <summary>
/// The value that a rule compares with. "Greater than 1.125" is another number for an English person than for the engine, so it is stored in the way that means only one thing and shown the
/// way each person writes, just like the values of the steps (<see cref="TypedValue"/>). A text that is looked for stays as it was typed.
/// </summary>
public static class ConditionValue
{
    /// <param name="type">The type of the field; nothing for a column of the file.</param>
    public static Condition Store(Condition condition, FieldType? type, string language)
    {
        ArgumentNullException.ThrowIfNull(condition);
        var isOrder = condition.Comparison is Comparison.IsGreater or Comparison.IsLess;
        return !isOrder && (type is null || condition.Comparison is not (Comparison.Is or Comparison.IsNot)) ? condition
            : type is FieldType.Date or FieldType.DateTime || (isOrder && TypedValue.IsDate(condition.Value, language)) ? condition with { Value = TypedValue.Date(condition.Value, language) }
            : isOrder || TypedValue.IsNumber(type!.Value) ? condition with { Value = TypedValue.Number(condition.Value, language) }
            : condition;
    }

    /// <summary>As the person reads it.</summary>
    /// <inheritdoc cref="Store" path="/param"/>
    public static string Show(Condition condition, FieldType? type, string language)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return condition.Comparison is Comparison.IsGreater or Comparison.IsLess || (type is { } known && TypedValue.IsNumber(known) && condition.Comparison is Comparison.Is or Comparison.IsNot)
            ? TypedValue.ShowNumber(condition.Value, language)
            : condition.Value;
    }
}
