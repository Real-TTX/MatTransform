using System.Globalization;
using System.Text;
using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Deliveries;

/// <summary>A list that looks like the last one goes out, and one that looks like something else waits. Each case is a whole file that goes through the profile.</summary>
public sealed class RunCompareTests
{
    private static readonly TargetField[] Fields =
    [
        new("brand", "Lieferant", "brand", FieldType.Text) { Required = true },
        new("sku", "Artikelnummer", "sku", FieldType.Text) { Required = true },
        new("name", "Bezeichnung", "name", FieldType.Text),
        new("gtin", "EAN", "gtin", FieldType.Gtin),
        new("price", "Preis netto", "price", FieldType.Money),
        new("pack", "VPE", "pack", FieldType.WholeNumber),
    ];

    private static readonly RowRule Cheap = new ReportWhen(new Condition("price", Comparison.IsLess, "1"));

    static RunCompareTests() => AllTexts.Load();

    [Fact]
    public void The_same_list_with_some_new_prices_and_articles_says_nothing()
    {
        Assert.Empty(Compare(Rows(100), Rows(100)));
        Assert.Empty(Compare(Rows(100), Rows(100, price: i => Price(i) * 1.04m)));
        Assert.Empty(Compare(Rows(100), Rows(130)));
        Assert.Empty(Compare(Rows(100), Rows(100).Reverse()));
        Assert.Empty(Compare(Rows(100), Rows(100).Skip(30))); // the 30 most prominent ones are gone
    }

    [Fact]
    public void The_same_headings_with_other_articles_wait()
    {
        Assert.Equal("Kein Artikel kommt aus der letzten Liste. Ist die Datei von „Falkner“?", Only(CheckCode.OtherArticles, Compare(Rows(100), Rows(100, number: i => $"PL{i}"))));
        Assert.Equal("Von 50 Artikeln der letzten Liste sind nur 9 dabei. Ist die Datei von „Falkner“?", Only(CheckCode.OtherArticles, Compare(Rows(100), Rows(100, number: i => i <= 9 ? $"FK-{i}" : $"PL{i}"))));
        Assert.Equal("Kein Artikel kommt aus der letzten Liste. Ist die Datei von „Falkner“?", Only(CheckCode.OtherArticles, Compare(Rows(3), Rows(3, number: i => $"PL{i}")))); // a short list too
        Assert.Empty(Compare(Rows(100), Rows(100, number: i => i <= 10 ? $"fk-{i} " : $"PL{i}")));
    }

    /// <summary>Two suppliers count their articles from 1.</summary>
    [Fact]
    public void Known_numbers_of_other_articles_wait()
    {
        var reasons = Compare(Rows(100, number: i => $"{i}"), Rows(100, number: i => $"{i}", name: i => $"Lampe {i}", gtin: i => Gtin(i + 5000)));
        Assert.Equal("Unter 50 von 50 bekannten Nummern steht ein anderer Artikel. Ist die Datei von „Falkner“?", Only(CheckCode.OtherNames, reasons));
        Assert.Empty(Compare(Rows(100), Rows(100, name: i => $"Lampe {i}"))); // the EAN is still the same
    }

    [Theory]
    [InlineData("1.19", "Preis netto ist im Mittel 19 % höher als letztes Mal.")]
    [InlineData("0.84", "Preis netto ist im Mittel 16 % niedriger als letztes Mal.")]
    [InlineData("100", "Preis netto ist rund 100-mal so hoch wie letztes Mal.")]
    [InlineData("0.01", "Preis netto ist im Mittel 99 % niedriger als letztes Mal.")]
    public void Prices_that_are_shifted_by_a_factor_wait(string factor, string expected)
    {
        var by = decimal.Parse(factor, CultureInfo.InvariantCulture);
        Assert.Equal(expected, Assert.Single(Compare(Rows(100), Rows(100, price: i => (Price(i) * by) + 0.0001m)), reason => reason.Code is CheckCode.PriceHigher or CheckCode.PriceLower or CheckCode.PriceTimes).Text("de"));
    }

    [Fact]
    public void A_part_of_the_prices_that_is_shifted_waits_wherever_it_stands()
    {
        Assert.Equal("Preis netto ist bei 5 von 50 Artikeln stark gesprungen.", Only(CheckCode.PricesUneven, Compare(Rows(100), Rows(100, price: i => i <= 5 ? Price(i) * 100 : Price(i)))));
        Only(CheckCode.PriceHigher, Compare(Rows(400), Rows(400, price: i => i > 350 ? Price(i) * 100 : Price(i)))); // none of the articles that were kept is among them
    }

    [Fact]
    public void Prices_that_are_missing_wait()
    {
        Assert.Equal("Preis netto fehlt bei 1 Artikel. Letztes Mal bei 0.", Only(CheckCode.FieldMissing, Compare(Rows(100), Rows(100, price: i => i == 77 ? null : Price(i)))));
        Assert.Equal("Preis netto fehlt bei 40 Artikeln. Letztes Mal bei 3.", Only(CheckCode.FieldMissing, Compare(Rows(100, price: i => i <= 3 ? null : Price(i)), Rows(100, price: i => i <= 40 ? null : Price(i)))));
        Assert.Empty(Compare(Rows(100, price: i => i <= 10 ? null : Price(i)), Rows(100, price: i => i <= 11 ? null : Price(i)))); // as always
        Only(CheckCode.FieldMissing, Compare(Rows(100), Rows(100, price: i => i <= 20 ? 0 : Price(i)))); // for nothing
    }

    [Fact]
    public void Another_field_that_is_empty_all_of_a_sudden_waits() =>
        Assert.Equal("EAN fehlt bei 60 Artikeln. Letztes Mal bei 0.", Only(CheckCode.FieldMissing, Compare(Rows(100), Rows(100, gtin: i => i <= 60 ? "" : Gtin(i)))));

    [Fact]
    public void Half_of_the_rows_wait_and_so_do_many_more()
    {
        Assert.Equal("Nur 50 Artikel. Letztes Mal waren es 100.", Only(CheckCode.FewerRows, Compare(Rows(100), Rows(50))));
        Assert.Equal("Nur 1 Artikel. Letztes Mal waren es 100.", Compare(Rows(100), Rows(1)).Single(reason => reason.Code == CheckCode.FewerRows).Text("de"));
        Assert.Equal("1.400 Artikel. Letztes Mal waren es 100.", Only(CheckCode.MoreRows, Compare(Rows(100), Rows(1400))));
        Assert.Empty(Compare(Rows(100), Rows(67)));
    }

    [Fact]
    public void Many_rows_that_stay_out_wait()
    {
        var before = Rows(100, pack: i => i <= 2 ? "zwei" : "10");
        Assert.Equal("20 Zeilen bleiben draußen. Letztes Mal waren es 2.", Text(CheckCode.MoreHeldBack, Compare(before, Rows(100, pack: i => i <= 20 ? "zwei" : "10"))));
        Assert.Empty(Compare(before, Rows(100, pack: i => i <= 4 ? "zwei" : "10")));
        Assert.Equal("11 Zeilen bleiben draußen. Letztes Mal waren es 2.", Only(CheckCode.MoreHeldBack, Compare(before, Rows(100, pack: i => i <= 11 ? "zwei" : "10")))); // few, and yet a large part of the list
        Assert.Contains(Compare(Rows(1000, pack: i => i <= 2 ? "zwei" : "10"), Rows(1000, pack: i => i <= 20 ? "zwei" : "10")), reason => reason.Code == CheckCode.MoreHeldBack); // a small part, and yet many more
        Assert.Equal("VPE: „zwei“ ist keine Zahl, 20 Zeilen. Letztes Mal waren es 2.", Text(CheckCode.MoreFound, Compare(before, Rows(100, pack: i => i <= 20 ? "zwei" : "10"))));
    }

    [Fact]
    public void A_kind_of_error_that_is_new_waits()
    {
        Assert.Equal("Neu in dieser Datei: VPE: „auf Anfrage“ ist keine Zahl, 3 Zeilen.", Only(CheckCode.NewFinding, Compare(Rows(100), Rows(100, pack: i => i <= 3 ? "auf Anfrage" : "10"))));
        Assert.Equal("Neu in dieser Datei: VPE: „auf Anfrage“ ist keine Zahl, 1 Zeile.", Only(CheckCode.NewFinding, Compare(Rows(100), Rows(100, pack: i => i <= 1 ? "auf Anfrage" : "10"))));
    }

    /// <summary>The place of a rule changes when somebody puts another one in front. What it does is the same.</summary>
    [Fact]
    public void A_rule_is_known_by_what_it_does()
    {
        var some = Rows(100, price: i => i <= 5 ? 0.5m : Price(i)).ToList();
        var other = new ReportWhen(new Condition("price", Comparison.IsGreater, "100000"));
        Only(CheckCode.ChangedSince, Compare(some, some, [Cheap], [other, Cheap]));
        Assert.Equal("Neu in dieser Datei: Eine Regel meldet 5 Zeilen.", Text(CheckCode.NewReport, Compare(some, some, [], [Cheap])));
        Assert.Equal("Eine Regel meldet 30 Zeilen. Letztes Mal waren es 5.", Text(CheckCode.MoreReports, Compare(some, Rows(100, price: i => i <= 30 ? 0.5m : Price(i)), [Cheap], [Cheap])));
    }

    [Fact]
    public void A_profile_that_does_something_else_now_waits()
    {
        Assert.Equal("Profil, Ziel oder Regeln haben sich seit der letzten Ausgabe geändert.", Only(CheckCode.ChangedSince, Compare(Rows(100), Rows(100), [], [Cheap])));
        var last = Run(Rows(100), [Cheap]).Run;
        (last.Seen, last.Basis) = ("with an answer for one file", last.Seen);
        Assert.Empty(Compare(last, Rows(100), [Cheap])); // the answer was only for that file, and the profile is still the same
    }

    private static IReadOnlyList<CheckReason> Compare(IEnumerable<string> before, IEnumerable<string> now, IReadOnlyList<RowRule>? then = null, IReadOnlyList<RowRule>? rules = null) => Compare(Run(before, then ?? []).Run, now, rules ?? []);

    private static IReadOnlyList<CheckReason> Compare(DeliveryRun last, IEnumerable<string> now, IReadOnlyList<RowRule> rules)
    {
        var (run, pass) = Run(now, rules, last.Sample);
        return pass.Compare(last, run, run.Seen, "Falkner");
    }

    private static (DeliveryRun Run, RunPass Pass) Run(IEnumerable<string> rows, IReadOnlyList<RowRule> rules, ResultSample? last = null)
    {
        var profile = new Profile
        {
            Fields = [new FieldMapping("brand") { Steps = [new FixedValue("Falkner")] }, .. new[] { "sku", "name", "gtin", "price", "pack" }.Select(name => new FieldMapping(name, name))],
            ResultRules = rules,
        };
        var input = new RunInput(profile, Fields, new Dictionary<string, RuleContent>(), new Dictionary<string, string>(), [new RunOutput("o", "Webshop", new Output("{lieferant}", new CsvFormat()) { AllOtherFields = true })], []) { Prices = ["price"] };
        using var table = SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes("sku;name;gtin;price;pack\n" + string.Join('\n', rows))), "x.csv");
        var pass = new RunPass(table, input, _ => { }, last);
        pass.Count();
        var run = new DeliveryRun { Input = input, Seen = input.Seen() };
        pass.Fill(run);
        return (run, pass);
    }

    private static IEnumerable<string> Rows(int count, Func<int, string>? number = null, Func<int, string>? name = null, Func<int, string>? gtin = null, Func<int, decimal?>? price = null, Func<int, string>? pack = null) =>
        Enumerable.Range(1, count).Select(i => string.Join(';', number?.Invoke(i) ?? $"FK-{i}", name?.Invoke(i) ?? $"Ordner {i}", gtin?.Invoke(i) ?? Gtin(i), (price is null ? Price(i) : price(i))?.ToString("0.00", CultureInfo.GetCultureInfo("de")), pack?.Invoke(i) ?? "10"));

    private static decimal Price(int i) => 1.25m + (i % 40);

    /// <summary>With the right check digit.</summary>
    private static string Gtin(int i)
    {
        var digits = (400_638_100_000 + i).ToString(CultureInfo.InvariantCulture);
        return digits + ((10 - (digits.Select((digit, place) => (digit - '0') * (place % 2 == 0 ? 1 : 3)).Sum() % 10)) % 10);
    }

    private static string Only(CheckCode code, IReadOnlyList<CheckReason> reasons)
    {
        Assert.Equal([code], reasons.Select(reason => reason.Code));
        return Text(code, reasons);
    }

    private static string Text(CheckCode code, IReadOnlyList<CheckReason> reasons)
    {
        var reason = reasons.Single(reason => reason.Code == code);
        Assert.DoesNotContain('{', reason.Text("en"));
        return reason.Text("de");
    }
}
