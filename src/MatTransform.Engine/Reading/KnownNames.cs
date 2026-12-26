using MatTransform.Engine.Mapping;

namespace MatTransform.Engine.Reading;

/// <summary>
/// The words suppliers write above their columns. The shape of the cells alone cannot tell "Artikel | 36 | 38" from "Rohr | 5 | 7" or "Bezeichnung 1" from "Kupferrohr 15".
/// Only a whole cell counts: "Preis netto" and "Art.-Nr." are names, "Farbe weiß" is a value.
/// </summary>
internal static class KnownNames
{
    private const int LongestName = 40;

    /// <summary>Columns with one of these hold words, and a number in them is out of place.</summary>
    private static readonly HashSet<string> Texts = Words(
        "einheit unit me farbe color colour marke brand hersteller manufacturer hinweis notiz note bemerkung kommentar comment bild bilder image picture foto url link");

    private static readonly HashSet<string> Names =
    [
        .. ValueName.Prices, .. ValueName.PricesAlone, .. ValueName.ArticleNumbers, .. ValueName.References, .. ValueName.Labels,
        .. Words("nummer typ type style variante variant rabatt discount mwst steuer tax vat waehrung currency kosten "
            + "menge quantity qty quantite bestand stock lager verfuegbarkeit availability lieferzeit ve vpe "
            + "groesse size gewicht weight laenge length breite width hoehe height durchmesser diameter mass masse material merkmal norm "
            + "ware herkunft ursprung origin lieferant supplier vendor kategorie category gruppe group gueltig valid datum date"),
        .. Texts,
    ];

    /// <summary>What may stand beside such a word. Alone it is no name.</summary>
    private static readonly HashSet<string> Beside = Words("ab bis von neu alt neuer alter new old short long list from pro je per in der des of eur euro usd chf gbp "
        + "kg mm cm m² m³ ml g t stk stueck bestell order part code inkl exkl zzgl ohne incl excl ht");

    /// <summary>Listenpreis, Mindestmenge and Warengruppe.</summary>
    private static readonly string[] Endings = ["preis", "preise", "price", "menge", "gruppe", "einheit", "bezeichnung", "beschreibung", "bestand", "gewicht", "name", "text", "datum"];

    /// <summary>The letters M and L alone are sizes, m and l are units.</summary>
    private static readonly HashSet<string> Units = Words("€ $ £ % EUR Eur eur Euro USD CHF GBP mm cm dm m m² m³ g kg t ml cl l h W kW V Stk Stk. St St. Stück pcs");

    /// <summary>What stands between two units or in front of one: €/Stk, in cm.</summary>
    private static readonly HashSet<string> BesideUnit = Words("in je pro per");

    /// <summary>A second row of the header may say in what the columns are measured: € or [mm].</summary>
    public static bool IsUnit(string cell)
    {
        var parts = cell.Trim(' ', '(', ')', '[', ']').Split((char[])[' ', '/'], StringSplitOptions.RemoveEmptyEntries);
        return Array.Exists(parts, Units.Contains) && Array.TrueForAll(parts, part => Units.Contains(part) || BesideUnit.Contains(part));
    }

    public static bool Contains(string cell)
    {
        var text = cell.Trim();

        // "Lieferant:" stands in a title in front of its value, and "no" is an answer
        if (text.Length is 0 or > LongestName || text.EndsWith(':') || text.Equals("no", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // what stands in brackets says more about the column: Gewicht (g), Preis [EUR]
        var bracket = text.IndexOfAny(['(', '[']);
        var words = ColumnName.Of(bracket > 0 ? text[..bracket] : text).Words;
        return words.Any(IsName) && words.All(word => IsName(word) || Beside.Contains(word) || (word.Length == 1 && char.IsAsciiDigit(word[0])));
    }

    /// <summary>The column of this name holds words and no numbers.</summary>
    public static bool HoldsText(string name) => ColumnName.Of(name).Words is { Count: > 0 } words && Texts.Contains(words[^1]);

    private static bool IsName(string word) => Names.Contains(word) || Array.Exists(Endings, word.EndsWith);

    private static HashSet<string> Words(string words) => new(words.Split(' '), StringComparer.Ordinal);
}
