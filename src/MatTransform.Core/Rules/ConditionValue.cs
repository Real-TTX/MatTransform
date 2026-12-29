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
        return !IsRead(condition.Comparison) ? condition : condition with
        {
            Value = IsNumber(condition, type) && !TypedValue.IsDate(condition.Value, language) ? TypedValue.Number(condition.Value, language) : TypedValue.Compared(condition.Value, language),
        };
    }

    /// <summary>What was typed, in words that cannot be taken for another number or another day. Nothing when nobody would.</summary>
    public static string? ReadAs(Comparison comparison, string? value, string language) => IsRead(comparison) && value is not null ? TypedValue.ReadAs(value, language) : null;

    private static bool IsNumber(Condition condition, FieldType? type) => condition.Comparison is Comparison.IsGreater or Comparison.IsLess || (type is { } known && TypedValue.IsNumber(known));

    /// <summary>The value may be a number or a day. What is only looked for in a text stays a text.</summary>
    private static bool IsRead(Comparison comparison) => comparison is Comparison.Is or Comparison.IsNot or Comparison.IsGreater or Comparison.IsLess;

    /// <summary>As the person reads it.</summary>
    /// <inheritdoc cref="Store" path="/param"/>
    public static string Show(Condition condition, FieldType? type, string language)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return !IsRead(condition.Comparison) ? condition.Value
            : IsNumber(condition, type) ? TypedValue.ShowNumber(condition.Value, language)
            : TypedValue.ShowPlain(condition.Value, language);
    }
}
