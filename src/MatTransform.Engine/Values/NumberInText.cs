using System.Text.RegularExpressions;

namespace MatTransform.Engine.Values;

/// <summary>
/// The first number in a text and what stands around it. Everything that looks for a number in a cell asks here, so that a step, a condition and the style of a column
/// see the same one: 12,50- EUR, ($12.50), CHF 1'250.-, 1.250,- €/Stück, ab 1.000 Stück.
/// </summary>
/// <param name="Number">With its separators, and with a minus in front when it is below zero. 1.250,- is 1.250,00, because only a decimal sign has a dash behind it.</param>
/// <param name="Unit">In small letters, empty when there is none. € and EUR are the same.</param>
/// <param name="IsMoney">There is a currency.</param>
/// <param name="Word">A short word in front: "ab", "VE".</param>
/// <param name="Alone">Nothing else stands in the text. F-4410 and 160 x 80 are more than a number.</param>
/// <param name="Unclear">"10 500 ml" is ten or ten thousand five hundred, and nothing in the text says which.</param>
internal readonly partial record struct NumberInText(string Number, string Unit = "", bool IsMoney = false, string Word = "", bool Alone = true, bool Unclear = false)
{
    // no "three capital letters": 10 500 STK is no money
    private const string Currency = @"(?:(?:US)?\p{Sc}|(?<!\p{L})(?:EURO?|[Ee]uro?|USD|CHF|S?Fr\.|GBP|PLN|CZK|SEK|DKK|NOK|HUF|zł|Kč|kr)(?!\p{L}))";

    // the long dash only counts in front, 12,– € is no credit
    private const string Minus = @"[\-\u2212\u2013]";
    private const string MinusBehind = @"[\-\u2212]";
    private const string Sign = @"[+\-\u2212\u2013]";

    /// <summary>Null when there is no number.</summary>
    public static NumberInText? Find(string text)
    {
        var digit = text.AsSpan().IndexOfAnyInRange('0', '9');
        if (digit < 0)
        {
            return null;
        }

        // .99 begins in front of its first digit
        var match = Digits().Match(text, Math.Max(digit - 1, 0));

        var (number, before, after) = (match.Groups["number"].Value, text[..match.Index], text[(match.Index + match.Length)..]);
        if (match.Groups["dash"] is { Success: true, ValueSpan: var dash } && !number.Contains(dash[0], StringComparison.Ordinal) && number.AsSpan().ContainsAny('.', ','))
        {
            number = $"{number}{dash[0]}00";
        }

        var (front, behind) = (Front().Match(before), Behind().Match(after));
        var alone = front.Success && behind.Success && front.Groups["open"].Success == behind.Groups["close"].Success;
        var money = front.Groups["money"] is { Success: true } first ? first.Value : behind.Groups["money"].Value;
        var word = front.Groups["word"].Value;
        string[] units = [Code(money), Plain(behind.Groups["unit"].Value), Plain(behind.Groups["per"].Value)];
        var unit = alone ? string.Join('/', units.Where(part => part.Length > 0)) : string.Empty;

        // one group behind a blank may be a number of its own, unless decimals, a currency behind it or an otherwise empty cell speak against it
        var unclear = match.Groups["gap"].Value == " " && match.Groups["group"].Captures.Count == 1 && !match.Groups["decimals"].Success && !match.Groups["dash"].Success
            && !MoneyFirst().IsMatch(after) && !(alone && word.Length == 0 && unit == Code(money));
        var negative = NegativeFront().IsMatch(before) || NegativeBehind().IsMatch(after) || (alone && money.Length > 0 && front.Groups["open"].Success);
        return new NumberInText(negative ? $"-{number}" : number, unit, alone && money.Length > 0, alone ? word : string.Empty, alone, unclear);
    }

    /// <summary>One of the two has no unit, or both have the same one.</summary>
    public bool FitsUnitOf(NumberInText other) => Unit.Length == 0 || other.Unit.Length == 0 || Unit == other.Unit;

    private static string Plain(string unit) => unit.TrimEnd('.').ToLowerInvariant();

    private static string Code(string currency) => Plain(currency) switch
    {
        "€" or "eu" or "euro" => "eur",
        "$" or "us$" => "usd",
        "£" => "gbp",
        "fr" or "sfr" => "chf",
        "zł" => "pln",
        "kč" => "czk",
        var code => code,
    };

    // Groups behind blanks, then digits with any other separator, then .99 without a zero. The last one never begins behind a digit or a letter: Nr.5 is five.
    [GeneratedRegex(@"(?<number>[1-9][0-9]{0,2}(?<gap>[ \u00A0\u202F\u2009])(?<group>[0-9]{3})(?![0-9])(?:\k<gap>(?<group>[0-9]{3})(?![0-9]))*(?<decimals>[.,][0-9]+)?"
        + @"|[0-9](?:[0-9]|[.,'’](?=[0-9]))*"
        + @"|(?:(?<![0-9\p{L}.,])|(?<=" + Currency + @"))[.,][0-9]+)"
        + @"(?<dash>[.,]" + Minus + "{1,2}(?![0-9]))?", RegexOptions.CultureInvariant)]
    private static partial Regex Digits();

    [GeneratedRegex(@"^\s*(?:" + Sign + @"?\s*(?:(?<money>" + Currency + @")\s*)?(?<open>\(\s*)?(?:(?<money>" + Currency + @")\s*)?" + Sign + @"?\s*"
        + @"|(?<word>\p{L}{1,4}\.?)\s+(?:(?<money>" + Currency + @")\s*)?" + Sign + "?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Front();

    [GeneratedRegex("^" + MinusBehind + @"?\s*(?:(?<money>" + Currency + ")" + MinusBehind + @"?|(?<unit>[%‰]|°?\p{L}{1,5}[²³]?\.?))?(?:\s*/\s*(?<per>\p{L}+[²³]?\.?))?"
        + @"\s*(?<close>\)\s*(?:(?<money>" + Currency + @")\s*)?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Behind();

    [GeneratedRegex(@"^\s*" + Currency, RegexOptions.CultureInvariant)]
    private static partial Regex MoneyFirst();

    // the minus only counts when it does not hang on a word and does not divide two: LV-10 and "Rohr - 10" are ten
    [GeneratedRegex(@"(?:^|[\s(]|\p{Sc})" + Minus + @"$|^\s*(?:" + Currency + @"\s*)?" + Minus + @"\s*(?:" + Currency + @"\s*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex NegativeFront();

    // 12,50- EUR and 12,50 EUR-, as some systems write it; 2-3 is a range and 10-STK a unit
    [GeneratedRegex("^" + MinusBehind + @"\s*(?:$|" + Currency + @")|^\s*" + Currency + MinusBehind + @"\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex NegativeBehind();
}
