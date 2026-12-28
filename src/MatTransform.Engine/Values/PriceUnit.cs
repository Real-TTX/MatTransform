namespace MatTransform.Engine.Values;

/// <summary>What stands beside the number in a cell with a price. "12,50 €" and "12,50 $" give the same number, and "12,50 €/100 Stk" is another price.</summary>
public static class PriceUnit
{
    /// <returns>In small letters: eur, usd, eur/100stk. Nothing when the cell says none.</returns>
    public static string Of(Value cell)
    {
        if (cell.Kind != ValueKind.Text)
        {
            return "";
        }

        var text = cell.AsText();
        return NumberInText.Find(text) is not { } found ? "" : found.Alone ? found.Unit : NumberInText.CurrencyIn(text);
    }

    /// <summary>The currency that a cell names, as shops write it: EUR. Nothing when it names none, or one that several countries have, such as kr.</summary>
    public static string? CurrencyIn(Value cell) => cell.Kind == ValueKind.Text && NumberInText.CurrencyIn(cell.AsText()) is { Length: 3 } code ? code.ToUpperInvariant() : null;

    /// <summary>Whether two cells speak of the same. A currency that only one of them names is no contradiction, but a price for a hundred pieces is one.</summary>
    public static bool Fits(string one, string other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);
        return one == other || (Currency(one) is { } first && Currency(other) is { } second && (first.Length == 0 || second.Length == 0));
    }

    /// <returns>Nothing when more than a currency is named.</returns>
    private static string? Currency(string unit) => unit.Contains('/', StringComparison.Ordinal) || unit.Any(char.IsDigit) ? null : unit;
}
