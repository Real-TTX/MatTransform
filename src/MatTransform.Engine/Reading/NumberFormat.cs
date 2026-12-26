using System.Globalization;
using System.Text;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>
/// Some formats of Excel say that a number is something else: 00000 is a code, and 0% is a hundredth. Then the cell says what the sheet shows, 00042 and 19%.
/// All other formats only change how a number looks.
/// </summary>
internal static class NumberFormat
{
    public static Value Read(double number, string? format)
    {
        if (string.IsNullOrEmpty(format) || format == "General")
        {
            return Decimals.FromDouble(number);
        }

        // a second part is for negative numbers
        var parts = Parts(format);
        if (parts.Exists(part => part is { IsText: false, Character: '%' }))
        {
            return Decimals.FromDouble(number) is { Kind: ValueKind.Number } value && Math.Abs(value.Number) < 1e20m ? Value.Of(Percent(value.Number * 100)) : Decimals.FromDouble(number);
        }

        return Code(number, parts) is { } code ? Value.Of(code) : Decimals.FromDouble(number);
    }

    /// <summary>With a comma, because a German column is the usual case, and never with three places: 7,125% could also be seven thousand.</summary>
    private static string Percent(decimal number)
    {
        var text = Decimals.ToText(number).Replace('.', ',');
        return (text.Length - text.IndexOf(',', StringComparison.Ordinal) == 4 && text.Contains(',', StringComparison.Ordinal) ? text + "0" : text) + "%";
    }

    /// <summary>At least two zeros and nothing else but fixed text: 000 000 and "F-"0000.</summary>
    private static string? Code(double number, List<(char Character, bool IsText)> parts)
    {
        var zeros = parts.Count(part => part is { IsText: false, Character: '0' });
        if (zeros is < 2 or > 28 || number < 0 || number >= 1e15 || Math.Floor(number) != number || parts.Exists(part => !part.IsText && part.Character is not ('0' or ' ' or '-' or '/' or '(' or ')')))
        {
            return null;
        }

        var digits = ((decimal)number).ToString(new string('0', zeros), CultureInfo.InvariantCulture);
        var code = new StringBuilder();
        var next = 0;
        foreach (var part in parts)
        {
            if (part is { IsText: false, Character: '0' })
            {
                // more digits than zeros all stand at the first zero
                var take = next == 0 ? digits.Length - zeros + 1 : 1;
                code.Append(digits, next, take);
                next += take;
            }
            else
            {
                code.Append(part.Character);
            }
        }

        return code.ToString();
    }

    /// <summary>The characters of the first part of the format. Text stands in quotes or behind a backslash.</summary>
    private static List<(char Character, bool IsText)> Parts(string format)
    {
        var parts = new List<(char, bool)>();
        var quoted = false;
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (quoted)
            {
                parts.Add((c, true));
            }
            else if (c == '\\' && i + 1 < format.Length)
            {
                parts.Add((format[++i], true));
            }
            else if (c == ';')
            {
                break;
            }
            else
            {
                parts.Add((c, false));
            }
        }

        return parts;
    }
}
