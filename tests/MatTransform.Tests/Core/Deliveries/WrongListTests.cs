using System.Globalization;
using MatTransform.Core.Deliveries;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using static MatTransform.Tests.Core.Deliveries.TwoLists;

namespace MatTransform.Tests.Core.Deliveries;

/// <summary>Lists that look like the last one from the top and are wrong all the same. None of them may go out without a person.</summary>
public sealed class WrongListTests
{
    private const int Long = 3000;

    /// <summary>The first rows are right in each of them, so it does not help to look there.</summary>
    [Fact]
    public void What_is_wrong_further_down_waits()
    {
        var last = Run(Rows(Long, price: Uneven)).Run;
        Assert.Contains("verglichenen Artikeln anders als letztes Mal.", Only(CheckCode.ValuesChanged, Now(name: i => $"Ordner {(i > 60 ? i - 1 : i)}")), StringComparison.Ordinal);
        Only(CheckCode.PricesUneven, Now(price: i => Uneven(i > 60 ? i - 1 : i)));
        Only(CheckCode.PricesUneven, Now(price: i => i > Long * 0.5 ? Uneven(i - 1) : Uneven(i)));
        Only(CheckCode.PricesUneven, Now(price: i => i > Long * 0.98 ? Uneven(i) * 100 : Uneven(i)));
        Only(CheckCode.PricesUneven, Now(price: i => i > Long * 0.98 ? Uneven(i) / 100 : Uneven(i)));
        Only(CheckCode.OtherArticles, Now(number: i => i > 60 ? $"PL{i}" : $"FK-{i}", name: i => i > 60 ? $"Lampe {i}" : $"Ordner {i}", gtin: i => Gtin(i > 60 ? i + 50_000 : i)));
        Assert.Empty(Now());

        IReadOnlyList<CheckReason> Now(Func<int, string>? number = null, Func<int, string>? name = null, Func<int, string>? gtin = null, Func<int, decimal?>? price = null) => Compare(last, Rows(Long, number, name, gtin, price ?? Uneven));
        static decimal? Uneven(int i) => 1 + (i * 7919 % 4001 / 10m);
    }

    [Fact]
    public void Columns_that_are_mixed_up_wait()
    {
        Assert.Equal(["Bezeichnung ist bei allen 100 Artikeln gleich: „rot“. Letztes Mal war das nicht so.", "Farbe ist bei 100 von 100 verglichenen Artikeln anders als letztes Mal."],
            Compare(Rows(100), Rows(100, name: _ => "rot", colour: i => $"Ordner {i}")).Select(reason => reason.Text("de")));
        Assert.Equal("EAN ist bei 100 von 100 verglichenen Artikeln anders als letztes Mal.", Only(CheckCode.ValuesChanged, Compare(Rows(100), Rows(100, gtin: i => Gtin(i + 1)))));
        Assert.Equal("VPE ist bei 100 von 100 verglichenen Artikeln anders als letztes Mal.", Only(CheckCode.ValuesChanged, Compare(Rows(100), Rows(100, pack: _ => "1"))));
        Assert.Equal("Währung ist bei 100 von 100 verglichenen Artikeln anders als letztes Mal.", Only(CheckCode.ValuesChanged, Compare(Rows(100), Rows(100, currency: _ => "USD"))));
        Only(CheckCode.ValuesChanged, Compare(Rows(100), Rows(100, colour: i => i <= 50 ? "blau" : "rot")));
        Assert.Empty(Compare(Rows(100), Rows(100, colour: i => i <= 49 ? "blau" : "rot")));
        Assert.Empty(Compare(Rows(2), Rows(2, colour: _ => "blau"))); // two articles may always be an exception
    }

    [Fact]
    public void Only_three_fields_are_named()
    {
        var reasons = Compare(Rows(100, stock: _ => "7"), Rows(100, name: i => $"Lampe {i}", pack: _ => "1", stock: _ => "8", colour: _ => "blau", currency: _ => "USD"));
        Assert.Equal([CheckCode.ValuesChanged, CheckCode.ValuesChanged, CheckCode.ValuesChanged, CheckCode.MoreFields], reasons.Select(reason => reason.Code));
        Assert.Equal("Und 2 weitere Felder sind anders.", Text(CheckCode.MoreFields, reasons));
        Assert.Equal("Und 1 weiteres Feld ist anders.", Text(CheckCode.MoreFields, Compare(Rows(100, stock: _ => "7"), Rows(100, pack: _ => "1", stock: _ => "8", colour: _ => "blau", currency: _ => "USD"))));
    }

    /// <summary>The stock is another one every month. Somebody has let it go once, and from then on that is what the field is like.</summary>
    [Fact]
    public void A_field_that_always_changes_waits_once()
    {
        var january = Run(Month(1)).Run;
        var february = Next(january, Month(2));
        Assert.Equal("Bestand ist bei 100 von 100 verglichenen Artikeln anders als letztes Mal.", Only(CheckCode.ValuesChanged, february.Reasons));
        var march = Next(february.Run, Month(3));
        Assert.Empty(march.Reasons);
        Assert.Empty(Next(march.Run, Month(4)).Reasons);
        Only(CheckCode.ValuesChanged, Compare(march.Run, Rows(100, stock: i => $"{(i * 5) + 1}", pack: i => $"{(i * 5) + 4}"))); // the other fields are still held to what they were

        static IEnumerable<string> Month(int month) => Rows(100, stock: i => $"{(i * 5) + month}");
    }

    [Theory]
    [InlineData("{0} $", "Preis netto steht bei 100 von 100 verglichenen Artikeln in „USD“ statt „EUR“.")]
    [InlineData("CHF {0}", "Preis netto steht bei 100 von 100 verglichenen Artikeln in „CHF“ statt „EUR“.")]
    [InlineData("{0} €/100 Stk", "Preis netto steht bei 100 von 100 verglichenen Artikeln in „EUR/100 Stk“ statt „EUR“.")]
    [InlineData("{0} $ netto", "Preis netto steht bei 100 von 100 verglichenen Artikeln in „USD“ statt „EUR“.")]
    [InlineData("{0}", "Bei Preis netto steht nicht mehr „EUR“.")]
    [InlineData("{0} EUR", null)]
    public void Another_unit_in_the_cell_of_the_price_waits(string cell, string? expected)
    {
        var reasons = Compare(Rows(100, cell: i => $"{Written(Price(i))} €"), Rows(100, cell: i => string.Format(CultureInfo.InvariantCulture, cell, Written(Price(i)))));
        Assert.Equal(expected, reasons.Count == 0 ? null : (Assert.Single(reasons) with { Example = null }).Text("de"));
    }

    [Fact]
    public void A_unit_that_was_not_there_waits_and_so_do_a_few_prices_with_another_one()
    {
        Assert.Equal("Preis netto steht jetzt in „USD“. Letztes Mal stand nichts dabei.", Only(CheckCode.UnitNew, Compare(Rows(100), Rows(100, cell: i => $"{Written(Price(i))} $"))));
        Assert.Contains(Compare(Rows(100, cell: Euro), Rows(100, cell: i => i <= 3 ? $"{Written(Price(i))} $" : Euro(i))), reason => reason.Code == CheckCode.UnitChanged);
        Assert.Empty(Compare(Rows(100, cell: Euro), Rows(100, cell: i => i <= 30 ? Written(Price(i))! : Euro(i)))); // a price without a sign says nothing else

        static string Euro(int i) => $"{Written(Price(i))} €";
    }

    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(Long)]
    public void Rows_that_are_there_twice_wait(int count)
    {
        var once = Rows(count).ToList();
        Assert.EndsWith("verglichenen Artikeln stehen mehrmals in der Liste. Letztes Mal waren es 0.", Only(CheckCode.Repeated, Compare(once, [.. once, .. once])), StringComparison.Ordinal);
        Only(CheckCode.Repeated, Compare(once, [.. once, .. once, .. once])); // no field tells these apart, but it is known which one did
        var twice = Run([.. once, .. once]).Run;
        Assert.Empty(Compare(twice, [.. once, .. once])); // this supplier sends every article twice
        Assert.Empty(Compare(once, [.. once, once[0], once[1]]));
    }

    [Fact]
    public void Articles_with_new_numbers_wait()
    {
        Assert.Equal("40 von 100 verglichenen Artikeln haben neue Nummern.", Only(CheckCode.NewNumbers, Compare(Rows(100), Rows(100, number: i => i <= 40 ? $"N{i}" : $"FK-{i}"))));
        Assert.Equal("100 von 100 verglichenen Artikeln haben neue Nummern.", Only(CheckCode.NewNumbers, Compare(Rows(100), Rows(100, number: i => $"N{i}"))));
        Only(CheckCode.NewNumbers, Compare(Rows(2), Rows(2, number: i => $"N{i}")));
        Assert.Empty(Compare(Rows(100), Rows(100, number: i => i <= 9 ? $"N{i}" : $"FK-{i}")));
        Assert.Empty(Compare(Rows(100, name: _ => "Ordner", gtin: _ => ""), Rows(100, number: i => i <= 30 ? $"N{i}" : $"FK-{i}", name: _ => "Ordner", gtin: _ => ""))); // new articles: nothing says that they are the old ones
    }

    /// <summary>A program for tables has taken the numbers for numbers.</summary>
    [Theory]
    [InlineData("00", "")]
    [InlineData("", "00")]
    public void Numbers_that_have_lost_their_zeros_wait(string before, string now) =>
        Assert.Equal("40 von 100 verglichenen Artikeln haben neue Nummern.", Only(CheckCode.NewNumbers, Compare(Numbers(before), Numbers(now))));

    /// <summary>One number for all sizes: the size belongs to it.</summary>
    [Fact]
    public void Sizes_of_one_article_are_told_apart()
    {
        var last = Run(Sizes(i => Price(i))).Run;
        Assert.Equal(["sku", "colour"], last.Articles.Key);
        Assert.Empty(Compare(last, Sizes(i => Price(i))));
        Assert.Empty(Compare(last, Sizes(i => Price(i)).Reverse()));
        Only(CheckCode.PricesUneven, Compare(last, Sizes(i => i % 3 == 0 ? Price(i) * 5 : Price(i)))); // only one of the sizes
        Only(CheckCode.OtherArticles, Compare(last, Sizes(i => Price(i), "PL")));

        static IEnumerable<string> Sizes(Func<int, decimal> price, string number = "FK") =>
            Rows(90, number: i => $"{number}-{(i + 2) / 3}", name: _ => "Hose", gtin: _ => "", colour: i => "SML"[i % 3].ToString(), price: i => price(i));
    }

    /// <summary>The list is sorted by size, so the first rows look as if the number were enough.</summary>
    [Fact]
    public void Sizes_that_only_come_later_are_compared_too()
    {
        var last = Run(Sizes(1)).Run;
        Assert.Empty(Compare(last, Sizes(1)));
        Only(CheckCode.PricesUneven, Compare(last, Sizes(7)));

        static IEnumerable<string> Sizes(int times) => Rows(4500, number: i => $"FK-{(i - 1) % 1500}", name: _ => "Hose", gtin: _ => "", colour: i => "SML"[(i - 1) / 1500].ToString(), price: i => i > 3000 ? Price(i) * times : Price(i));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_whole_number_tells_articles_apart_and_when_nothing_does_every_list_waits(bool isRequired)
    {
        TargetField[] whole = [.. Fields.Select(field => field.Id == "sku" ? field with { Type = FieldType.WholeNumber, Required = isRequired } : field)];
        var last = Run(Numbered(0), fields: whole).Run;
        Assert.Empty(Compare(last, Numbered(0), fields: whole));
        Only(CheckCode.OtherArticles, Compare(last, Numbered(5000), fields: whole));

        var nothing = Run(Nameless()).Run;
        Assert.Equal("Kein Feld unterscheidet die Artikel. Vergleiche die Liste selbst mit der letzten.", Only(CheckCode.NothingToTell, Compare(nothing, Nameless())));

        static IEnumerable<string> Numbered(int from) => Rows(100, number: i => $"{from + i}", name: _ => "Ordner", gtin: _ => "");
        static IEnumerable<string> Nameless() => Rows(100, number: _ => "A", name: _ => "Ordner", gtin: _ => "");
    }

    /// <summary>The common articles cost the same, only the mix is another one.</summary>
    [Fact]
    public void Other_articles_make_no_other_prices()
    {
        Assert.Empty(Compare(Rows(18), Rows(30, price: i => i > 18 ? 90 : Price(i))));
        Assert.Empty(Compare(Rows(100), Rows(80, price: i => Price(i))));
        Assert.Equal("Preis netto ist im Durchschnitt der Liste 250 % höher. Es sind 22 andere Artikel dabei.", Only(CheckCode.AverageHigher, Compare(Rows(18), Rows(40, price: i => i > 18 ? 90 : Price(i)))));
        Assert.Equal("Preis netto ist im Durchschnitt der Liste 67 % niedriger. Es sind 22 andere Artikel dabei.", Only(CheckCode.AverageLower, Compare(Rows(18), Rows(40, price: i => i > 18 ? 1.2m : Price(i)))));
        Assert.DoesNotContain(Compare(Rows(40), Rows(40, number: i => $"PL{i}", name: i => $"Lampe {i}", gtin: i => Gtin(i + 500), price: i => Price(i) * 14)), reason => reason.Code != CheckCode.OtherArticles);
    }

    [Fact]
    public void Some_missing_prices_are_no_news_when_there_were_some_before()
    {
        Assert.Empty(Gaps(3, 12));
        Only(CheckCode.FieldMissing, Gaps(3, 17));
        Only(CheckCode.FieldMissing, Gaps(0, 1));
        Only(CheckCode.FieldMissing, Compare(Rows(10, price: i => i <= 1 ? null : Price(i)), Rows(10, price: i => i <= 3 ? null : Price(i)))); // a large part of a short list

        static IReadOnlyList<CheckReason> Gaps(int before, int now) => Compare(Rows(1000, price: i => i <= before ? null : Price(i)), Rows(1000, price: i => i <= now ? null : Price(i)));
    }

    /// <summary>Somebody has added a field to the target for another supplier.</summary>
    [Fact]
    public void A_field_that_the_profile_does_not_fill_changes_nothing()
    {
        var last = Run(Rows(100)).Run;
        Assert.Empty(Compare(last, Rows(100), fields: [.. Fields, new TargetField("weight", "Gewicht", "weight", FieldType.Number)]));
        Only(CheckCode.ChangedSince, Compare(last, Rows(100), fields: [.. Fields.Select(field => field.Id == "pack" ? field with { Maximum = 500 } : field)]));
        Only(CheckCode.ChangedSince, Compare(Run(Rows(100), [Heavy]).Run, Rows(100), [Heavy], [.. Fields, new TargetField("weight", "Gewicht", "weight", FieldType.Number)])); // a rule asks for it
    }

    [Fact]
    public void Rows_that_stay_out_say_nothing_about_prices() =>
        Assert.DoesNotContain(Compare(Rows(100), Rows(100, price: i => i <= 20 ? Price(i) * 100 : Price(i), pack: i => i <= 20 ? "zwei" : "10")), reason => reason.Code is CheckCode.PricesUneven or CheckCode.PriceTimes);

    /// <summary>The same articles every month, whatever stands above or below them, and never more than are needed.</summary>
    [Fact]
    public void The_articles_that_are_compared_do_not_depend_on_where_they_stand()
    {
        var all = Rows(5000).ToList();
        var (one, other) = (Run(all).Run.Articles, Run(all.AsEnumerable().Reverse()).Run.Articles);
        Assert.Equal(ArticleSample.Most, one.Rows.Count);
        Assert.False(one.IsWhole);
        Assert.Equal(one.Rows.Select(row => row[0]), other.Rows.Select(row => row[0]));
        Assert.InRange(one.Rows.Count(row => int.Parse(row[0]![3..], CultureInfo.InvariantCulture) > 2500), 400, 600);
        Assert.Equal(["gtin", "name"], one.Telling.Order());
    }

    private static RowRule Heavy => new ReportWhen(new Condition("weight", Comparison.IsGreater, "100"));

    private static IEnumerable<string> Numbers(string zeros) => Rows(100, number: i => i % 5 < 2 ? $"{zeros}{1000 + i}" : $"{71_000 + i}", name: _ => "Ordner", gtin: _ => "");
}
