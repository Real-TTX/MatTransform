using System.Globalization;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using static MatTransform.Tests.Core.Deliveries.TwoLists;

namespace MatTransform.Tests.Core.Deliveries;

/// <summary>A list that looks like the last one goes out, and one that looks like something else waits. Each case is a whole file that goes through the profile.</summary>
public sealed class RunCompareTests
{
    private static readonly RowRule Cheap = new ReportWhen(new Condition("price", Comparison.IsLess, "1"));

    [Fact]
    public void The_same_list_with_some_new_prices_and_articles_says_nothing()
    {
        Assert.Empty(Compare(Rows(100), Rows(100)));
        Assert.Empty(Compare(Rows(100), Rows(100, price: i => Price(i) * 1.04m)));
        Assert.Empty(Compare(Rows(100), Rows(130)));
        Assert.Empty(Compare(Rows(100), Rows(100).Reverse()));
        Assert.Empty(Compare(Rows(100), Rows(100).Skip(20))); // the 20 most prominent ones are gone
        Assert.Empty(Compare(Rows(3000), Rows(3000).Reverse()));
    }

    /// <summary>They are said at the field, and no supplier means anything by them.</summary>
    [Fact]
    public void Blanks_around_a_text_do_not_let_a_list_wait()
    {
        var spaced = Rows(100, colour: i => i <= 40 ? "rot " : "rot").ToList();
        Assert.Contains(Run(spaced).Run.Findings, finding => finding.Code == ProblemCode.SpacesAround);
        Assert.Empty(Compare(Rows(100, colour: _ => "rot"), spaced));
    }

    [Fact]
    public void What_does_no_harm_stands_below_what_is_missing()
    {
        CountedFinding[] found = [Of(ProblemCode.SpacesAround, false, 9), Of(ProblemCode.Missing, false, 3), Of(ProblemCode.Rounded, false, 5), Of(ProblemCode.NotANumber, true, 1)];
        Assert.Equal([ProblemCode.NotANumber, ProblemCode.Rounded, ProblemCode.Missing, ProblemCode.SpacesAround], CountedFinding.Sorted(found).Select(finding => finding.Code));

        static CountedFinding Of(ProblemCode code, bool blocks, int rows) => new(Stage.Field, code, blocks, rows, [], HasMore: false, []);
    }

    [Fact]
    public void The_same_headings_with_other_articles_wait()
    {
        Assert.Equal("Keiner von 100 verglichenen Artikeln der letzten Liste ist dabei. Ist die Datei von „Falkner“?", Only(CheckCode.OtherArticles, Compare(Rows(100), Other(100, 0))));
        Assert.Equal("Von 100 verglichenen Artikeln der letzten Liste sind nur 49 dabei. Ist die Datei von „Falkner“?", Only(CheckCode.OtherArticles, Compare(Rows(100), Other(100, 49))));
        Assert.Equal("Keiner von 3 verglichenen Artikeln der letzten Liste ist dabei. Ist die Datei von „Falkner“?", Only(CheckCode.OtherArticles, Compare(Rows(3), Other(3, 0)))); // a short list too
        Assert.Empty(Compare(Rows(100), Other(100, 50, "fk-{0} "))); // the sign is the same in small letters

        static IEnumerable<string> Other(int count, int known, string number = "FK-{0}") =>
            Rows(count, number: i => i <= known ? string.Format(CultureInfo.InvariantCulture, number, i) : $"PL{i}", name: i => i <= known ? $"Ordner {i}" : $"Lampe {i}", gtin: i => Gtin(i <= known ? i : i + 5000));
    }

    /// <summary>Two suppliers count their articles from 1.</summary>
    [Fact]
    public void Known_numbers_of_other_articles_wait()
    {
        var reasons = Compare(Rows(100, number: i => $"{i}"), Rows(100, number: i => $"{i}", name: i => $"Lampe {i}", gtin: i => Gtin(i + 5000)));
        Assert.Equal("Unter 100 von 100 bekannten Nummern steht ein anderer Artikel. Ist die Datei von „Falkner“?", Only(CheckCode.OtherNames, reasons));
        Only(CheckCode.ValuesChanged, Compare(Rows(100), Rows(100, name: i => $"Lampe {i}"))); // the EAN is still the same
    }

    [Theory]
    [InlineData("1.19", "Preis netto ist im Mittel 19 % höher als letztes Mal, z. B. FK-56: 20,53 statt 17,25.")]
    [InlineData("0.84", "Preis netto ist im Mittel 16 % niedriger als letztes Mal, z. B. FK-66: 22,89 statt 27,25.")]
    [InlineData("100", "Preis netto ist rund 100-mal so hoch wie letztes Mal, z. B. FK-66: 2.725,00 statt 27,25.")]
    [InlineData("0.01", "Preis netto ist im Mittel 99 % niedriger als letztes Mal, z. B. FK-57: 0,18 statt 18,25.")]
    public void Prices_that_are_shifted_by_a_factor_wait(string factor, string expected)
    {
        var by = decimal.Parse(factor, CultureInfo.InvariantCulture);
        Assert.Equal(expected, Assert.Single(Compare(Rows(100), Rows(100, price: i => (Price(i) * by) + 0.0001m)), reason => reason.Code is CheckCode.PriceHigher or CheckCode.PriceLower or CheckCode.PriceTimes).Text("de"));
    }

    [Fact]
    public void A_part_of_the_prices_that_is_shifted_waits_wherever_it_stands()
    {
        Assert.Equal("Preis netto ist bei 5 von 100 verglichenen Artikeln stark gesprungen, z. B. FK-4: 525,00 statt 5,25.", Only(CheckCode.PricesUneven, Compare(Rows(100), Rows(100, price: i => i <= 5 ? Price(i) * 100 : Price(i)))));
        Only(CheckCode.PricesUneven, Compare(Rows(400), Rows(400, price: i => i > 396 ? Price(i) * 100 : Price(i)))); // four at the very end
        Only(CheckCode.PricesUneven, Compare(Rows(20), Rows(20, price: i => i == 20 ? Price(i) * 100 : Price(i)))); // one is much in a short list
        Assert.Empty(Compare(Rows(400), Rows(400, price: i => i is 7 or 8 ? Price(i) * 4 : Price(i)))); // two that were corrected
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
    public void A_list_that_was_cut_waits_and_so_does_one_with_many_more_rows()
    {
        Assert.Equal("Nur 50 Artikel. Letztes Mal waren es 100.", Only(CheckCode.FewerRows, Compare(Rows(100), Rows(50))));
        Only(CheckCode.FewerRows, Compare(Rows(100), Rows(79)));
        Assert.Equal("Nur 1 Artikel. Letztes Mal waren es 100.", Compare(Rows(100), Rows(1)).Single(reason => reason.Code == CheckCode.FewerRows).Text("de"));
        Assert.Equal("1.400 Artikel. Letztes Mal waren es 100.", Only(CheckCode.MoreRows, Compare(Rows(100), Rows(1400))));
        Assert.Empty(Compare(Rows(100), Rows(80)));
    }

    [Fact]
    public void Many_rows_that_stay_out_wait()
    {
        var before = Rows(100, pack: i => i <= 2 ? "zwei" : "10");
        Assert.Empty(Compare(before, Rows(100, pack: i => i <= 4 ? "zwei" : "10")));
        Assert.Equal("11 Zeilen bleiben draußen. Letztes Mal waren es 2.", Only(CheckCode.MoreHeldBack, Compare(before, Rows(100, pack: i => i <= 11 ? "zwei" : "10")))); // few, and yet a large part of the list
        Assert.Equal("VPE: „zwei“ ist keine Zahl, 20 Zeilen. Letztes Mal waren es 2.", Only(CheckCode.MoreFound, Compare(before, Rows(100, pack: i => i <= 20 ? "zwei" : "10")))); // it says why they stay out, and nobody needs to hear it twice
        Only(CheckCode.MoreFound, Compare(Rows(1000, pack: i => i <= 2 ? "zwei" : "10"), Rows(1000, pack: i => i <= 20 ? "zwei" : "10"))); // a small part, and yet many more
        Only(CheckCode.NewFinding, Compare(Rows(100), Rows(100, pack: i => i <= 40 ? "zwei" : "10"))); // the 60 that are left need no word of their own
        Assert.Equal([CheckCode.FewerRows, CheckCode.NewFinding], Compare(Rows(200), Rows(100, pack: i => i <= 40 ? "zwei" : "10")).Select(reason => reason.Code)); // here others are gone too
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
        (last.Seen, last.Basis, last.Input) = ("with an answer for one file", last.Basis, last.Input with { Profile = last.Input.Profile with { SharedForAllFields = true } });
        Assert.Empty(Compare(last, Rows(100), [Cheap])); // the answer was only for that file, and the profile is still the same
    }
}
