using MatTransform.Engine.Mapping;

namespace MatTransform.Engine.Reading;

/// <summary>
/// The words suppliers write above their columns. The shape of the cells alone cannot tell "Artikel | 36 | 38" from "Rohr | 5 | 7" or "Bezeichnung 1" from "Kupferrohr 15".
/// Only a whole cell counts: "Preis netto" and "Art.-Nr." are names, "Farbe weiß" is a value.
/// </summary>
internal static class KnownNames
{
    private const int LongestName = 40;

    private static readonly HashSet<string> Names = Words(
        "nummer artikel article item id sku ean gtin upc mpn asin isbn name titel title text bezeichnung beschreibung description produkt product modell model typ type variante variant "
        + "preis preise price prices ek vk uvp rrp msrp netto brutto net gross rabatt discount mwst steuer tax vat waehrung currency kosten cost "
        + "menge quantity qty bestand stock lager verfuegbarkeit availability lieferzeit einheit unit me ve vpe "
        + "farbe color colour groesse size gewicht weight laenge length breite width hoehe height durchmesser diameter mass masse material merkmal norm "
        + "marke brand hersteller manufacturer lieferant supplier vendor kategorie category gruppe group gueltig valid datum date hinweis notiz note bemerkung kommentar comment "
        + "bild bilder image picture foto url link "
        + "reference designation prix quantite codice descrizione prezzo referencia descripcion precio omschrijving prijs");

    /// <summary>What may stand beside such a word. Alone it is no name.</summary>
    private static readonly HashSet<string> Beside = Words("ab bis von neu alt neuer alter new old from pro je per in der des of eur euro usd chf gbp kg mm cm ml stk stueck bestell order part code inkl exkl zzgl ohne incl excl ht");

    /// <summary>Listenpreis, Mindestmenge and Warengruppe.</summary>
    private static readonly string[] Endings = ["preis", "preise", "price", "menge", "gruppe", "einheit", "bezeichnung", "beschreibung", "bestand", "gewicht", "name", "text", "datum"];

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

    private static bool IsName(string word) => Names.Contains(word) || Array.Exists(Endings, word.EndsWith);

    private static HashSet<string> Words(string words) => new(words.Split(' '), StringComparer.Ordinal);
}
