namespace MatTransform.Engine.Values;

public static class YesNoReader
{
    private static readonly HashSet<string> Yes = new(StringComparer.OrdinalIgnoreCase) { "ja", "j", "wahr", "true", "yes", "y", "x" };
    private static readonly HashSet<string> No = new(StringComparer.OrdinalIgnoreCase) { "nein", "n", "falsch", "false", "no", "-" };

    /// <summary>Words for yes and no, and numbers: a stock above zero is a yes.</summary>
    public static Outcome Read(Value value, NumberStyle style)
    {
        if (value.IsBlank)
        {
            return Value.Empty;
        }

        switch (value.Kind)
        {
            case ValueKind.YesNo:
                return value;
            case ValueKind.Number:
                return Value.Of(value.Number > 0);
            case ValueKind.Date or ValueKind.Error:
                return Outcome.Bad(ProblemCode.NotYesNo, value.AsText());
        }

        var text = value.AsText().Trim();
        if (Yes.Contains(text) || No.Contains(text))
        {
            return Value.Of(Yes.Contains(text));
        }

        var number = NumberReader.Read(text, style);
        return number.Problem is null ? Value.Of(number.Value.Number > 0) : Outcome.Bad(ProblemCode.NotYesNo, text);
    }
}
