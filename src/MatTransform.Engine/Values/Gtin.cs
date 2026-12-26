namespace MatTransform.Engine.Values;

/// <summary>EAN, UPC and GTIN: 8, 12, 13 or 14 digits, the last one is calculated from the others.</summary>
public static class Gtin
{
    public static Outcome Read(Value value)
    {
        if (value.IsBlank)
        {
            return Value.Empty;
        }

        var text = value.AsText().Trim();
        var digits = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        // thirteen zeros would even have the right check digit
        if (digits.Length is not (8 or 12 or 13 or 14) || !digits.All(char.IsAsciiDigit) || digits.All(c => c == '0'))
        {
            return Outcome.Bad(ProblemCode.NotAGtin, text);
        }

        return new Outcome(Value.Of(digits), CheckDigitFits(digits) ? null : new Problem(ProblemCode.GtinCheckDigit, digits));
    }

    private static bool CheckDigitFits(string digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            // counted from behind, every second digit weighs three times
            sum += (digits[digits.Length - 1 - i] - '0') * (i % 2 == 0 ? 1 : 3);
        }

        return sum % 10 == 0;
    }
}
