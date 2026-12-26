using MatTransform.Engine.Mapping;

namespace MatTransform.Engine.Reading;

/// <summary>What the name of a value, an object or a list says: a price, the number of an article, a name. <see cref="KnownNames"/> has the same words for the columns of a table.</summary>
/// <param name="IsPrice">Also of an object or a list, "prices" for example.</param>
/// <param name="IsNoPrice">A number behind this name is no price, even when it stands in one: price/quantity.</param>
/// <param name="IsNumber">May say which article it is: nr, code, sku. The code of a group or a currency is none.</param>
/// <param name="IsArticleNumber">Can be nothing else than the number of an article: sku, EAN, article number.</param>
/// <param name="IsId">Called id and nothing else: everything may have one.</param>
/// <param name="IsLabel">A number, an id or a name.</param>
/// <param name="IsMaterial">In lists from SAP the number of the article, else what it is made of.</param>
/// <param name="IsQuantity">From how many pieces a price counts, or for how many.</param>
/// <param name="IsGroup">Holds articles and is none itself: price lists, customers, categories.</param>
/// <param name="IsArticles">The name of a list of articles, or of one article: products, item, Artikel.</param>
/// <param name="IsTiers">The name of a list with the prices of one article: prices, tiers, Staffel.</param>
internal readonly record struct ValueName(
    bool IsPrice, bool IsNoPrice, bool IsNumber, bool IsArticleNumber, bool IsId, bool IsLabel, bool IsMaterial, bool IsQuantity, bool IsGroup, bool IsArticles, bool IsTiers)
{
    internal static readonly HashSet<string> Prices = Words("preis preise price prices ek vk uvp rrp msrp cost prix precio prezzo prijs pris cena");

    /// <summary>Alone they are a price, beside another word most often a weight.</summary>
    internal static readonly HashSet<string> PricesAlone = Words("netto brutto net gross");

    /// <summary>The numbers that only articles have.</summary>
    internal static readonly HashSet<string> ArticleNumbers = Words("sku ean gtin upc mpn isbn asin aid pid barcode");
    internal static readonly HashSet<string> References = Words("reference referenz referencia codice");
    internal static readonly HashSet<string> Labels = Words("id name title titel text bezeichnung designation description beschreibung descrizione descripcion omschrijving artikel article item product produkt modell model");

    private static readonly HashSet<string> Articles = Words("artikel article articles item items product products produkt produkte position positionen positions");
    /// <summary>How such a name ends, without an s.</summary>
    private static readonly string[] Groups = ["group", "gruppe", "gruppen", "customer", "kunde", "kunden", "category", "categorie", "kategorie", "kategorien", "pricelist", "preisliste", "preislisten"];
    private static readonly HashSet<string> Quantities = Words("from ab until bis to min max quantity qty menge");
    private static readonly HashSet<string> Tiers = Words("tier tiers break breaks staffel staffeln scale scales prices preise");

    /// <summary>What one pays for something else, and prices that stand for many articles.</summary>
    private static readonly HashSet<string> OtherPrices = Words("shipping versand delivery fracht min max minimum maximum total sum gesamt from ab until bis to date datum valid gueltig");

    /// <summary>A price unit is no price, but a unit price is one.</summary>
    private static readonly HashSet<string> BehindPrice = Words("unit einheit group groups gruppe gruppen list lists liste listen quantity qty menge count faktor factor type typ id nummer code");

    /// <summary>What else has a number: the number of a customer, a group or a currency is not the one of an article.</summary>
    private static readonly HashSet<string> OtherThings = Words(
        "kunden customer lieferanten supplier vendor auftrags order rechnungs invoice katalog catalog listen list page version status error response result "
        + "currency waehrung waehrungs country laender land language group gruppen warengruppen wg category kategorie store shop filial filiale lager warehouse location "
        + "tax steuer ust mwst vat zoll zolltarif customs hs tariff commodity color colour farb size unit zip post phone");

    public static ValueName Of(string name)
    {
        var words = ColumnName.Of(name);
        var all = words.Words;
        var price = all.Count - 1;
        while (price >= 0 && !IsPriceWord(all[price]))
        {
            price--;
        }

        var isPrice = (price >= 0 && !all.Any(OtherPrices.Contains) && !all.Skip(price + 1).Any(BehindPrice.Contains)) || (all.Count == 1 && PricesAlone.Contains(all[0]));
        var isOfOther = all.Count > 1 && OtherThings.Contains(all[^2]);
        var isCode = words.IsCode || (all.Count > 0 && all[^1] == "id");
        var isArticleNumber = all.Any(ArticleNumbers.Contains) || (isCode && all.Count > 1 && Articles.Contains(all[^2]));
        var isNumber = isArticleNumber || all.Any(References.Contains) || (words.IsCode && !isOfOther);
        return new ValueName(
            isPrice,
            !isPrice && all.Any(word => OtherPrices.Contains(word) || BehindPrice.Contains(word)),
            isNumber,
            isArticleNumber,
            all is ["id"],
            isNumber || (!isOfOther && all.Any(word => Labels.Contains(word) || word.EndsWith("name", StringComparison.Ordinal) || word.EndsWith("bezeichnung", StringComparison.Ordinal))),
            all is ["material"],
            all.Any(Quantities.Contains),
            Array.Exists(Groups, string.Concat(all).TrimEnd('s').EndsWith),
            all.Count > 0 && Articles.Contains(all[^1]),
            isPrice || all.Any(word => Tiers.Contains(word) || word.EndsWith("preise", StringComparison.Ordinal)));
    }

    /// <summary>Preis, Listenpreis, EK. The other words of the name may still say something else: price unit, price list.</summary>
    public static bool IsPriceWord(string word) => Prices.Contains(word) || word.EndsWith("preis", StringComparison.Ordinal) || word.EndsWith("price", StringComparison.Ordinal);

    private static HashSet<string> Words(string words) => new(words.Split(' '), StringComparer.Ordinal);
}
