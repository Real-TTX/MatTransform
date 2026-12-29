using System.Buffers;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MatTransform.Engine.Values;

/// <summary>
/// The first number in a text and what stands around it. Everything that looks for a number in a cell asks here, so that a step, a condition and the style of a column
/// see the same one: 12,50- EUR, ($12.50), CHF 1'250.-, 1.250,- €/Stück, ab 1.000 Stück.
/// </summary>
/// <param name="Number">With its separators, and with a minus in front when it is below zero. 1.250,- is 1.250,00, because only a decimal sign has a dash behind it.</param>
/// <param name="Unit">In small letters, empty when there is none. € and EUR are the same, and a price per piece is a price: eur, eur/100stk, stk, l/min.</param>
/// <param name="Currency">eur or chf, empty when the number is no price.</param>
/// <param name="Pieces">For how many the price is: 100 in €/100 Stk, 1 in €/m, and 0 when the text does not say it.</param>
/// <param name="Word">A short word in front: "ab", "VE".</param>
/// <param name="Alone">Nothing else stands in the text. F-4410 and 160 x 80 are more than a number.</param>
/// <param name="Unclear">"10 500 ml" is ten or ten thousand five hundred, and nothing in the text says which.</param>
internal readonly partial record struct NumberInText(string Number, string Unit = "", string Currency = "", int Pieces = 0, string Word = "", bool Alone = true, bool Unclear = false)
{
    // no "three capital letters": 10 500 STK is no money
    private const string AnyCurrency = @"(?:(?:US)?\p{Sc}|(?<!\p{L})(?:EURO?|[Ee]uro?|USD|CHF|S?Fr\.|GBP|PLN|CZK|SEK|DKK|NOK|HUF|zł|Kč|kr)(?!\p{L}))";

    /// <summary>The usual ones of them, for a quick look at a text.</summary>
    private static readonly SearchValues<string> Currencies = SearchValues.Create(["€", "$", "£", "EUR", "Eur", "eur", "USD", "CHF", "Fr.", "GBP", "PLN", "CZK", "SEK", "DKK", "NOK", "HUF", "zł", "Kč"], StringComparison.Ordinal);

    // the long dash only counts in front, 12,– € is no credit
    private const string Minus = @"[\-\u2212\u2013]";
    private const string MinusBehind = @"[\-\u2212]";
    private const string Sign = @"[+\-\u2212\u2013]";

    /// <summary>Blanks that are never given back: a cell with a thousand of them must not be tried in a million ways.</summary>
    private const string Blanks = @"(?>\s*)";

    private const string Piece = "stk";

    public bool IsMoney => !string.IsNullOrEmpty(Currency);

    public static bool MayHoldMoney(string text) => text.AsSpan().ContainsAny(Currencies);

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
        var money = front.Groups["money"] is { Success: true } first ? first.Value : behind.Groups["money"].Value;

        // without a currency a number behind the slash is one of its own: 3/4 Zoll
        var alone = front.Success && behind.Success && front.Groups["open"].Success == behind.Groups["close"].Success && (money.Length > 0 || !behind.Groups["many"].Success);
        var word = front.Groups["word"].Value;
        var (many, per) = (behind.Groups["many"].Value, Code(behind.Groups["per"].Value));
        string[] units = [Code(money), Code(behind.Groups["unit"].Value), Per(many, per, money.Length > 0)];
        var unit = alone ? string.Join('/', units.Where(part => part.Length > 0)) : string.Empty;
        var pieces = many.Length > 0 ? int.Parse(many, CultureInfo.InvariantCulture) : per.Length > 0 ? 1 : 0;

        // one group behind a blank may be a number of its own, unless decimals, a currency behind it or an otherwise empty cell speak against it
        var unclear = match.Groups["gap"].Value == " " && match.Groups["group"].Captures.Count == 1 && !match.Groups["decimals"].Success && !match.Groups["dash"].Success
            && !MoneyFirst().IsMatch(after) && !(alone && word.Length == 0 && unit == Code(money));
        var negative = NegativeFront().IsMatch(before) || NegativeBehind().IsMatch(after) || (alone && money.Length > 0 && front.Groups["open"].Success);
        return new NumberInText(negative ? $"-{number}" : number, unit, alone ? Code(money) : string.Empty, alone ? pieces : 0, alone ? word : string.Empty, alone, unclear);
    }

    /// <summary>The first currency in a text that holds more than a price, in small letters; empty when there is none.</summary>
    public static string CurrencyIn(string text) => MayHoldMoney(text) ? Code(Money().Match(text).Value) : string.Empty;

    /// <summary>One of the two has no unit, or both have the same one.</summary>
    public bool FitsUnitOf(NumberInText other) => Unit.Length == 0 || other.Unit.Length == 0 || Unit == other.Unit;

    /// <summary>What the price is for. €/100 is a hundred pieces, and one piece need not be said.</summary>
    private static string Per(string many, string unit, bool isMoney) => many is "" or "1" ? (isMoney && unit == Piece ? string.Empty : unit) : many + (unit.Length == 0 ? Piece : unit);

    private static string Code(string unit) => unit.TrimEnd('.').ToLowerInvariant() switch
    {
        "€" or "eu" or "euro" => "eur",
        "$" or "us$" => "usd",
        "£" => "gbp",
        "fr" or "sfr" => "chf",
        "zł" => "pln",
        "kč" => "czk",
        "st" or "stück" or "stueck" or "pc" or "pcs" => Piece,
        var code => code,
    };

    // Groups behind blanks, then digits with any other separator, then .99 without a zero. The last one never begins behind a digit or a letter: Nr.5 is five.
    [GeneratedRegex(@"(?<number>[1-9][0-9]{0,2}(?<gap>[ \u00A0\u202F\u2009])(?<group>[0-9]{3})(?![0-9])(?:\k<gap>(?<group>[0-9]{3})(?![0-9]))*(?<decimals>[.,][0-9]+)?"
        + @"|[0-9](?:[0-9]|[.,'’](?=[0-9]))*"
        + @"|(?:(?<![0-9\p{L}.,])|(?<=" + AnyCurrency + @"))[.,][0-9]+)"
        + @"(?<dash>[.,]" + Minus + "{1,2}(?![0-9]))?", RegexOptions.CultureInvariant)]
    private static partial Regex Digits();

    [GeneratedRegex("^" + Blanks + "(?:" + Sign + "?" + Blanks + "(?:(?<money>" + AnyCurrency + ")" + Blanks + @")?(?<open>\(" + Blanks + ")?(?:(?<money>" + AnyCurrency + ")" + Blanks + ")?" + Sign + "?" + Blanks
        + @"|(?<word>\p{L}{1,4}\.?)(?>\s+)(?:(?<money>" + AnyCurrency + ")" + Blanks + ")?" + Sign + "?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Front();

    // a price may be for a number of pieces: €/100 Stk.
    [GeneratedRegex("^" + MinusBehind + "?" + Blanks + "(?:(?<money>" + AnyCurrency + ")" + MinusBehind + @"?|(?<unit>[%‰]|°?\p{L}{1,5}[²³]?\.?))?"
        + "(?:" + Blanks + "/" + Blanks + "(?:(?<many>[0-9]{1,5})(?:" + Blanks + @"(?<per>\p{L}+[²³]?\.?))?|(?<per>\p{L}+[²³]?\.?)))?"
        + Blanks + @"(?<close>\)" + Blanks + "(?:(?<money>" + AnyCurrency + ")" + Blanks + ")?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Behind();

    [GeneratedRegex(AnyCurrency, RegexOptions.CultureInvariant)]
    private static partial Regex Money();

    [GeneratedRegex(@"^\s*" + AnyCurrency, RegexOptions.CultureInvariant)]
    private static partial Regex MoneyFirst();

    // the minus only counts when it does not hang on a word and does not divide two: LV-10 and "Rohr - 10" are ten
    [GeneratedRegex(@"(?:^|[\s(]|\p{Sc})" + Minus + "$|^" + Blanks + "(?:" + AnyCurrency + Blanks + ")?" + Minus + Blanks + "(?:" + AnyCurrency + Blanks + ")?$", RegexOptions.CultureInvariant)]
    private static partial Regex NegativeFront();

    // 12,50- EUR and 12,50 EUR-, as some systems write it; 2-3 is a range and 10-STK a unit
    [GeneratedRegex("^" + MinusBehind + @"\s*(?:$|" + AnyCurrency + @")|^\s*" + AnyCurrency + MinusBehind + @"\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex NegativeBehind();
}
