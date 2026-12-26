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

        var plain = Decimals.FromDouble(number);
        var sections = Sections(format);
        var hasConditions = sections.Exists(section => section.Condition.Length > 0);
        var parts = (hasConditions ? sections.Find(section => Fits(number, section.Condition)) : sections[number < 0 && sections.Count > 1 ? 1 : number == 0 && sections.Count > 2 ? 2 : 0])?.Parts ?? [];
        if (parts.Exists(part => part is { IsText: false, Character: '%' }))
        {
            return plain.Kind == ValueKind.Number && Math.Abs(plain.Number) < 1e20m ? Value.OfShown(Percent(plain.Number * 100), plain.Number * 100) : plain;
        }

        return Code(number, parts) is { } code ? Value.Of(code) : plain;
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

    /// <summary>A format has up to four sections: for numbers above zero, below zero, for zero and for texts, or for what their conditions say.</summary>
    private static List<Section> Sections(string format)
    {
        var sections = new List<Section> { new() };
        var quoted = false;
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            var parts = sections[^1].Parts;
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
            else if (c is '_' or '*')
            {
                // a blank as wide as the next character, or as many of it as fit into the cell
                i++;
            }
            else if (c == '[' && format.IndexOf(']', i) is var end and > 0)
            {
                // a colour, a language, a currency or a condition
                var inside = format[(i + 1)..end];
                i = end;
                if (inside.StartsWith('$'))
                {
                    parts.AddRange(inside[1..].Split('-')[0].Select(character => (character, true)));
                }
                else if (inside.Length > 0 && inside[0] is '<' or '>' or '=')
                {
                    sections[^1].Condition = inside;
                }
            }
            else if (c == ';')
            {
                sections.Add(new Section());
            }
            else
            {
                parts.Add((c, false));
            }
        }

        return sections;
    }

    /// <param name="condition">For example >=1000. A section without one takes what the others have left.</param>
    private static bool Fits(double number, string condition)
    {
        var sign = condition.TrimEnd("0123456789.-+Ee ".ToCharArray());
        _ = double.TryParse(condition.AsSpan(sign.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out var limit);
        return sign switch
        {
            "<" => number < limit,
            "<=" => number <= limit,
            ">" => number > limit,
            ">=" => number >= limit,
            "=" => number == limit,
            "<>" => number != limit,
            _ => condition.Length == 0,
        };
    }

    private sealed class Section
    {
        public string Condition { get; set; } = string.Empty;

        /// <summary>Text stands in quotes or behind a backslash.</summary>
        public List<(char Character, bool IsText)> Parts { get; } = [];
    }
}
