using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

/// <summary>A place in a JSON or XML file, with everything that has the same path: a list, an object or element in it, or a simple value. Attributes are values with an @ in front.</summary>
internal sealed class ListNode(string name, ListNode? parent)
{
    /// <summary>So many values are enough to see whether they are amounts, and so many whether they are all different.</summary>
    private const int AmountsToSee = 100;
    private const int NumbersToSee = 1000;

    private readonly HashSet<string> _different = new(StringComparer.Ordinal);
    private int _numbers;
    private int _looks;

    public string Name { get; } = name;

    public string Path { get; } = parent is null or { Path.Length: 0 } ? name : $"{parent.Path}/{name}";

    /// <summary>In the order in which they turn up.</summary>
    public OrderedDictionary<string, ListNode> Children { get; } = new(StringComparer.Ordinal);

    public ValueName Meaning { get; } = ValueName.Of(name);

    public int Rows { get; set; }

    /// <summary>A list in JSON, or an element that occurs at least twice inside of the same parent.</summary>
    public bool Repeats { get; set; }

    /// <summary>The entries of the list are objects or lists and not just words.</summary>
    public bool HoldsRecords { get; set; }

    /// <summary>Is no list, but may be the only article of the file. The user can choose it like a list.</summary>
    public bool IsArticle { get; set; }

    public bool HasText { get; private set; }

    /// <summary>Some values are numbers, with or without a currency.</summary>
    public bool HasAmounts { get; private set; }

    /// <summary>Has values inside and not just a word.</summary>
    public bool IsRecord => HoldsRecords || Children.Count > 0;

    /// <summary>The only article in "articles" is a list with one entry.</summary>
    public bool IsList => Repeats || (Children.Count > 0 && parent is not null && parent.Name.Length > Name.Length && parent.Name.StartsWith(Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The numbers of articles differ from entry to entry. In a list of tiers the same one comes again and again.</summary>
    public bool HasNumbersOfItsOwn => Meaning.IsNumber && _different.Count * 4 >= _numbers * 3;

    /// <summary>False when another value would tell nothing new.</summary>
    public bool WantsText => !HasText || (!HasAmounts && _looks < AmountsToSee) || (Meaning.IsNumber && _numbers < NumbersToSee);

    public ListNode Child(string name)
    {
        if (!Children.TryGetValue(name, out var child))
        {
            Children.Add(name, child = new ListNode(name, this));
        }

        return child;
    }

    public void Note(string text)
    {
        HasText = true;
        _looks++;
        HasAmounts = HasAmounts || (_looks <= AmountsToSee && text.Length <= 64 && NumberInText.Find(text) is { Alone: true });
        if (Meaning.IsNumber && _numbers < NumbersToSee)
        {
            _numbers++;
            _different.Add(text.Trim());
        }
    }

    /// <summary>This place and all places inside of it, the outer before the inner ones.</summary>
    public IEnumerable<ListNode> All()
    {
        var waiting = new Stack<ListNode>([this]);
        while (waiting.TryPop(out var node))
        {
            yield return node;
            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                waiting.Push(node.Children.GetAt(i).Value);
            }
        }
    }
}

/// <summary>What the name of a value or an object says: a price, the number of an article, a name.</summary>
/// <param name="IsPrice">Also of an object or a list, "prices" for example.</param>
/// <param name="IsNoPrice">A number behind this name is no price, even when it stands in one: price/quantity.</param>
internal readonly record struct ValueName(bool IsPrice, bool IsNoPrice, bool IsNumber, bool IsLabel)
{
    private static readonly HashSet<string> Prices = Words("preis preise price prices ek vk uvp rrp msrp cost prix precio prezzo prijs pris cena");

    /// <summary>Alone they are a price, beside another word most often a weight.</summary>
    private static readonly HashSet<string> PricesAlone = Words("netto brutto net gross");

    /// <summary>What one pays for something else, and prices that stand for many articles.</summary>
    private static readonly HashSet<string> OtherPrices = Words("shipping versand delivery fracht min max minimum maximum total sum gesamt from ab until bis to date datum valid gueltig");

    /// <summary>A price unit is no price, but a unit price is one.</summary>
    private static readonly HashSet<string> BehindPrice = Words("unit einheit group groups gruppe gruppen list lists liste listen quantity qty menge count factor faktor type typ id nummer code");

    private static readonly HashSet<string> Numbers = Words("aid pid upc mpn isbn asin barcode reference referenz referencia codice");
    private static readonly HashSet<string> Labels = Words("id name title titel text bezeichnung designation description beschreibung descrizione descripcion omschrijving artikel article item product produkt modell model");

    /// <summary>The number of a customer or a page is not the one of an article.</summary>
    private static readonly HashSet<string> NoArticles = Words("kunden customer lieferanten supplier vendor auftrags rechnungs invoice katalog catalog listen list page version");

    public static ValueName Of(string name)
    {
        var words = ColumnName.Of(name);
        var all = words.Words;
        var price = all.Count - 1;
        while (price >= 0 && !Prices.Contains(all[price]) && !all[price].EndsWith("preis", StringComparison.Ordinal) && !all[price].EndsWith("price", StringComparison.Ordinal))
        {
            price--;
        }

        var isPrice = (price >= 0 && !all.Any(OtherPrices.Contains) && !all.Skip(price + 1).Any(BehindPrice.Contains)) || (all.Count == 1 && PricesAlone.Contains(all[0]));
        var isNumber = all.Any(Numbers.Contains) || (words.IsCode && !(all.Count > 1 && NoArticles.Contains(all[^2])));
        return new ValueName(
            isPrice,
            !isPrice && all.Any(word => OtherPrices.Contains(word) || BehindPrice.Contains(word)),
            isNumber,
            isNumber || words.IsCode || all.Any(word => Labels.Contains(word) || word.EndsWith("name", StringComparison.Ordinal) || word.EndsWith("bezeichnung", StringComparison.Ordinal)));
    }

    private static HashSet<string> Words(string words) => new(words.Split(' '), StringComparer.Ordinal);
}
