using System.Globalization;
using System.Text.RegularExpressions;
using MatTransform.Core.Deliveries;
using static MatTransform.Tests.Core.Deliveries.TwoLists;

namespace MatTransform.Tests.Core.Deliveries;

/// <summary>Where each rule begins: just below it a list goes out, and just above it waits.</summary>
public sealed class BorderTests
{
    /// <summary>One slip of the keyboard, and nobody has touched the other prices.</summary>
    [Theory]
    [InlineData("112.4", "Preis netto ist bei 1 von 262 verglichenen Artikeln stark gesprungen, z. B. FK-131: 112,40 statt 11,24.")]
    [InlineData("89.92", "Preis netto ist bei 1 von 262 verglichenen Artikeln stark gesprungen, z. B. FK-131: 89,92 statt 11,24.")]
    [InlineData("89.91", null)]
    [InlineData("1.40", "Preis netto ist bei 1 von 262 verglichenen Artikeln stark gesprungen, z. B. FK-131: 1,40 statt 11,24.")]
    [InlineData("1.41", null)]
    public void A_single_price_waits_from_eight_times_on(string price, string? expected) =>
        Assert.Equal(expected ?? "", string.Join(' ', Compare(Rows(262, price: _ => 11.24m), Rows(262, price: i => i == 131 ? decimal.Parse(price, CultureInfo.InvariantCulture) : 11.24m)).Select(reason => reason.Text("de"))));

    /// <summary>Of a long list only a part is compared, and there one article stands for many.</summary>
    [Theory]
    [InlineData(3, 21, CheckCode.PricesUneven)]
    [InlineData(2, 21, null)]
    [InlineData(3, 19, null)]
    [InlineData(10, 4, CheckCode.PricesUneven)]
    [InlineData(9, 4, null)]
    public void In_a_long_list_three_prices_wait_from_twenty_times_on(int articles, int times, CheckCode? expected)
    {
        var last = Run(Rows(3000)).Run;
        var some = last.Articles.Rows.Take(articles).Select(row => row[0]).ToHashSet();
        Says(expected, Compare(last, Rows(3000, price: i => some.Contains($"FK-{i}") ? Price(i) * times : Price(i))));
    }

    /// <summary>One group of articles is gross now, and all others are as they were.</summary>
    [Theory]
    [InlineData(10, "1.19", "Preis netto ist bei 10 von 100 verglichenen Artikeln um dieselben 19 % gestiegen, z. B. FK: 119,00 statt 100,00.")]
    [InlineData(9, "1.19", null)]
    [InlineData(10, "1.16", "Preis netto ist bei 10 von 100 verglichenen Artikeln um dieselben 16 % gestiegen, z. B. FK: 116,00 statt 100,00.")]
    [InlineData(10, "1.15", null)]
    [InlineData(10, "0.84", "Preis netto ist bei 10 von 100 verglichenen Artikeln um dieselben 16 % gefallen, z. B. FK: 84,00 statt 100,00.")]
    public void A_tenth_that_moves_by_the_same_step_waits(int articles, string step, string? expected) =>
        Says(expected, Compare(Rows(100, price: _ => 100), Rows(100, price: i => i <= articles ? 100 * decimal.Parse(step, CultureInfo.InvariantCulture) : 100)));

    [Fact]
    public void A_step_is_only_the_same_when_it_is_and_three_articles_have_made_it()
    {
        Assert.Empty(Compare(Rows(100, price: _ => 100), Rows(100, price: i => i <= 20 ? 116 + (i * 2) : 100))); // each by another one
        Assert.Empty(Compare(Rows(10, price: _ => 100), Rows(10, price: i => i <= 2 ? 119 : 100)));
        Only(CheckCode.GroupHigher, Compare(Rows(10, price: _ => 100), Rows(10, price: i => i <= 3 ? 119 : 100)));
        Assert.Empty(Compare(Rows(100, price: _ => 1.99m), Rows(100, price: i => i <= 20 ? 2.37m : 1.99m))); // cents
    }

    /// <summary>In a short list a few offers are a fifth already.</summary>
    [Theory]
    [InlineData(300, 60, "Preis netto hat sich bei 60 von 300 verglichenen Artikeln um mehr als 20 % geändert, z. B. FK: 246,00 statt 100,00.")]
    [InlineData(300, 59, null)]
    [InlineData(299, 60, null)]
    public void A_fifth_that_is_far_from_the_old_prices_waits(int count, int articles, string? expected) =>
        Says(expected, Compare(Rows(count, price: _ => 100), Rows(count, price: i => i <= articles ? 126 + (i * 2) : 100)));

    /// <summary>They have nothing to be compared with but the others.</summary>
    [Theory]
    [InlineData(90, 10, 200, "Preis netto: Neue Artikel liegen um 200,00, bekannte um 20,00, z. B. FK: 200,00.")]
    [InlineData(81, 9, 200, null)]
    [InlineData(91, 10, 200, null)] // hardly a tenth of the list
    [InlineData(90, 10, 199, null)]
    [InlineData(90, 10, 2, "Preis netto: Neue Artikel liegen um 2,00, bekannte um 20,00, z. B. FK: 2,00.")]
    [InlineData(90, 10, 3, null)]
    public void New_articles_that_cost_ten_times_as_much_wait(int known, int added, int price, string? expected) =>
        Says(expected, Compare(Rows(known, price: _ => 20), Rows(known + added, price: i => i > known ? price : 20)));

    /// <summary>Another column has slipped into it.</summary>
    [Theory]
    [InlineData(19, 51, "Aktionspreis steht jetzt bei 51 von 100 Artikeln. Letztes Mal bei 19, z. B. FK: 9,90.")]
    [InlineData(20, 51, null)]
    [InlineData(19, 50, null)]
    [InlineData(0, 100, "Aktionspreis steht jetzt bei 100 von 100 Artikeln. Letztes Mal bei 0, z. B. FK: 9,90.")]
    public void A_field_that_was_empty_nearly_everywhere_waits_when_it_is_not_any_more(int before, int now, string? expected) =>
        Says(expected, Compare(Rows(100, offer: i => i <= before ? "9,90" : ""), Rows(100, offer: i => i <= now ? "9,90" : "")));

    [Fact]
    public void One_value_for_all_articles_waits_when_there_were_many()
    {
        var last = Stocks(i => $"{i % 4}");
        Assert.Equal("Bestand ist bei allen 100 Artikeln gleich: „0“. Letztes Mal war das nicht so.", Only(CheckCode.OneValue, Compare(last, Month(_ => "0"))));
        Assert.Empty(Compare(last, Month(i => i == 1 ? "7" : "0"))); // the stock is another one every time
        Assert.Empty(Compare(Stocks(i => $"{i % 3}"), Month(_ => "0")));
        Only(CheckCode.OneValue, Compare(Rows(100, colour: i => $"RAL {i % 4}"), Rows(100, colour: _ => "rot"))); // said once, and not that it has changed too
    }

    [Theory]
    [InlineData("KÃ¼bel", 3, "Bezeichnung hat bei 3 Artikeln kaputte Umlaute, zum Beispiel „KÃ¼bel“.")]
    [InlineData("K?bel", 3, "Bezeichnung hat bei 3 Artikeln kaputte Umlaute, zum Beispiel „K?bel“.")]
    [InlineData("â‚¬", 3, "Bezeichnung hat bei 3 Artikeln kaputte Umlaute, zum Beispiel „â‚¬“.")]
    [InlineData("K?bel", 2, null)]
    [InlineData("Âge", 3, null)]
    [InlineData("neu ?", 3, null)]
    [InlineData("shop.example/liste?nr=7", 3, null)]
    public void Broken_umlauts_wait(string word, int articles, string? expected) =>
        Says(expected, Compare(Rows(100), Rows(100, name: i => i <= articles ? $"{word} {i}" : $"Ordner {i}")));

    [Fact]
    public void Broken_umlauts_that_were_there_before_are_no_news()
    {
        var last = Run(Rows(1000, name: i => i <= 20 ? $"K?bel {i}" : $"Ordner {i}")).Run;
        Assert.Empty(Compare(last, Rows(1000, name: i => i <= 50 ? $"K?bel {i}" : $"Ordner {i}")));
        Only(CheckCode.BrokenLetters, Compare(last, Rows(1000, name: i => i <= 51 ? $"K?bel {i}" : $"Ordner {i}")));
        Assert.Equal("Bezeichnung hat bei 1 Artikel kaputte Umlaute: „K?bel“.", Only(CheckCode.BrokenLetters, Compare(Rows(5), Rows(5, name: i => i == 1 ? "K?bel 1" : $"Ordner {i}"))));
    }

    /// <summary>From the first list on: there is no earlier one from which anybody could learn that the day changes every month.</summary>
    [Theory]
    [InlineData("01.01.2027", "01.02.2027", null)]
    [InlineData("01.02.2027", "01.02.2027", null)]
    [InlineData("01.02.2027", "31.01.2027", "Gültig ab ist der 31. Januar 2027. Letztes Mal war es der 1. Februar 2027.")]
    [InlineData("01.01.2027", "31.12.2026", "Gültig ab ist der 31. Dezember 2026. Letztes Mal war es der 1. Januar 2027.")]
    public void One_day_for_all_articles_waits_only_when_it_is_an_earlier_one(string before, string now, string? expected) => Says(expected, Compare(Rows(262, valid: _ => before), Rows(262, valid: _ => now)));

    /// <summary>One digit in one cell of the supplier, and the shop shows no price for decades.</summary>
    [Theory]
    [InlineData("01.02.2027", "01.03.2072", "Gültig ab ist der 1. März 2072. Das ist mehr als ein Jahr hin.")]
    [InlineData("01.02.2027", "02.02.2028", "Gültig ab ist der 2. Februar 2028. Das ist mehr als ein Jahr hin.")]
    [InlineData("01.02.2027", "01.02.2028", null)]
    [InlineData("31.12.2099", "31.12.2099", null)] // the supplier writes that every month
    [InlineData("31.12.2099", "01.01.2100", null)]
    [InlineData("", "01.03.2072", "Gültig ab ist der 1. März 2072. Das ist mehr als ein Jahr hin.")]
    public void One_day_that_is_more_than_a_year_away_waits(string before, string now, string? expected) =>
        Assert.Equal(expected ?? "", string.Join(' ', Compare(Rows(262, valid: _ => before), Rows(262, valid: _ => now)).Where(reason => reason.Code != CheckCode.ValuesChanged && reason.Code != CheckCode.FieldFilled).Select(reason => reason.Text("de"))));

    /// <summary>The first list waits for a person anyway, and there the day is said too.</summary>
    [Fact]
    public void The_first_list_says_so_too()
    {
        Assert.Equal("Gültig ab ist der 1. März 2072. Das ist mehr als ein Jahr hin.", Only(CheckCode.FarDate, First(_ => "01.03.2072")));
        Assert.Empty(First(_ => "01.03.2027"));
        Assert.Empty(First(i => i <= 130 ? "01.03.2072" : "")); // not even half of the articles
        Only(CheckCode.FarDate, First(i => i <= 131 ? "01.03.2072" : ""));
        Assert.Empty(First(i => i == 1 ? "02.03.2072" : "01.03.2072")); // different days are what the supplier means

        static IReadOnlyList<CheckReason> First(Func<int, string> valid)
        {
            var (run, pass) = Run(Rows(262, valid: valid));
            return pass.Compare(null, run, run.Basis, "Falkner", Today);
        }
    }

    [Fact]
    public void Days_that_are_not_the_same_everywhere_are_values_like_all_others()
    {
        Only(CheckCode.ValuesChanged, Compare(Rows(100, valid: i => $"0{1 + (i % 2)}.01.2027"), Rows(100, valid: _ => "01.03.2027")));
        Assert.Empty(Compare(Rows(100, valid: i => i <= 2 ? "01.02.2027" : ""), Rows(100, valid: i => i <= 2 ? "01.01.2027" : ""))); // two articles speak for nobody else
    }

    /// <summary>Who has let new names go once has not said that every list may bring others.</summary>
    [Theory]
    [InlineData("name")]
    [InlineData("gtin")]
    public void A_name_and_an_EAN_never_count_as_changing_every_time(string field)
    {
        var january = Run(Rows(100)).Run;
        var february = Next(january, Other(1));
        Only(CheckCode.ValuesChanged, february.Reasons);
        Only(CheckCode.ValuesChanged, Compare(february.Run, Other(2)));

        IEnumerable<string> Other(int month) => field == "name" ? Rows(100, name: i => $"Ordner {i} Ausgabe {month}") : Rows(100, gtin: i => Gtin(i + (month * 1000)));
    }

    /// <summary>A stock that moves in half of the articles in one month moves in a third of them in the next.</summary>
    [Theory]
    [InlineData(50, 25, false)]
    [InlineData(50, 24, true)]
    [InlineData(49, 49, true)]
    public void A_stock_is_one_as_long_as_a_quarter_of_it_moves(int february, int march, bool waits)
    {
        var last = Next(Run(Sold(0, 0, 0)).Run, Sold(february, 0, 0)).Run;
        last = Next(last, Sold(february, march, 0)).Run;
        Says(waits ? CheckCode.ValuesChanged : null, Compare(last, Sold(february, march, 100)));

        static IEnumerable<string> Sold(params int[] months) => Rows(100, stock: i => $"{(i * 5) + months.Count(moved => i <= moved)}");
    }

    /// <summary>February comes twice. That says nothing about what is another one every month.</summary>
    [Fact]
    public void The_same_list_once_more_is_no_measure()
    {
        var february = Stocks(i => $"{i * 5}");
        var again = Next(february, Month(i => $"{i * 5}"));
        Assert.Empty(again.Reasons);
        Assert.Empty(Compare(again.Run, Month(i => $"{(i * 5) + 1}")));
    }

    /// <summary>The same prices in another order and with other names are the same prices, and one cent makes others.</summary>
    [Fact]
    public void A_list_is_known_by_its_articles_and_prices()
    {
        var first = Run(Rows(3000)).Run.Prices;
        Assert.Equal(first, Run(Rows(3000, name: i => $"Lampe {i}", stock: _ => "7", valid: _ => "01.02.2027").Reverse()).Run.Prices);
        Assert.NotEqual(first, Run(Rows(3000, price: i => i == 2999 ? Price(i) + 0.01m : Price(i))).Run.Prices);
        Assert.NotEqual(first, Run(Rows(3000, cell: i => $"{Written(Price(i))} $")).Run.Prices);
        Assert.NotEqual(first, Run(Rows(2999)).Run.Prices);
        Assert.NotEqual(first, Run(Rows(3000, price: i => Price(i is 1 or 2 ? 3 - i : i))).Run.Prices); // two have changed places
        Assert.Empty(Run(Rows(100, number: _ => "A", name: _ => "Ordner", gtin: _ => "")).Run.Prices);
    }

    [Fact]
    public void Fields_with_the_same_trouble_are_counted_and_not_repeated()
    {
        var reasons = Compare(Rows(100, offer: _ => "9,90"), Rows(100, price: i => Price(i) * 1.19m, offer: _ => "11,78"));
        Assert.Equal([CheckCode.PriceHigher, CheckCode.MoreFields], reasons.Select(reason => reason.Code));
        Assert.Equal("Und 1 weiteres Feld ist anders.", Text(CheckCode.MoreFields, reasons));
        Assert.Equal([CheckCode.PriceHigher, CheckCode.PriceLower], Compare(Rows(100, offer: _ => "9,90"), Rows(100, price: i => Price(i) * 1.19m, offer: _ => "5,00")).Select(reason => reason.Code));
    }

    /// <summary>Somebody has let another stock go in every article, and this one came last.</summary>
    private static DeliveryRun Stocks(Func<int, string> stock) => Next(Run(Rows(100, stock: i => $"{i}9", valid: _ => "01.01.2027")).Run, Rows(100, stock: stock, valid: _ => "01.02.2027")).Run;

    private static IEnumerable<string> Month(Func<int, string> stock) => Rows(100, stock: stock, valid: _ => "01.03.2027");

    private static void Says(CheckCode? expected, IReadOnlyList<CheckReason> reasons) => Assert.Equal(expected is { } code ? [code] : [], reasons.Select(reason => reason.Code));

    /// <summary>Which of several articles is named does not matter.</summary>
    private static void Says(string? expected, IReadOnlyList<CheckReason> reasons) => Assert.Equal(expected ?? "", Regex.Replace(string.Join(' ', reasons.Select(reason => reason.Text("de"))), "FK-[0-9]+", "FK"));
}
