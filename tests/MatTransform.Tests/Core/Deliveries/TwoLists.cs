using System.Globalization;
using System.Text;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Deliveries;

/// <summary>Takes two lists of a supplier through the profile, one after the other, and says what is different.</summary>
internal static class TwoLists
{
    public const string Headings = "sku;name;gtin;price;pack;stock;colour;currency;offer;valid";

    public static readonly TargetField[] Fields =
    [
        new("brand", "Lieferant", "brand", FieldType.Text) { Required = true },
        new("sku", "Artikelnummer", "sku", FieldType.Text) { Required = true },
        new("name", "Bezeichnung", "name", FieldType.Text),
        new("gtin", "EAN", "gtin", FieldType.Gtin),
        new("price", "Preis netto", "price", FieldType.Money),
        new("pack", "VPE", "pack", FieldType.WholeNumber),
        new("stock", "Bestand", "stock", FieldType.WholeNumber),
        new("colour", "Farbe", "colour", FieldType.Text),
        new("currency", "Währung", "currency", FieldType.Text),
        new("offer", "Aktionspreis", "offer", FieldType.Money),
        new("valid", "Gültig ab", "valid", FieldType.Date),
    ];

    /// <summary>The day on which the second list arrives.</summary>
    public static readonly DateOnly Today = new(2027, 2, 1);

    static TwoLists() => AllTexts.Load();

    public static IReadOnlyList<CheckReason> Compare(IEnumerable<string> before, IEnumerable<string> now, IReadOnlyList<RowRule>? then = null, IReadOnlyList<RowRule>? rules = null) => Compare(Run(before, then).Run, now, rules);

    public static IReadOnlyList<CheckReason> Compare(DeliveryRun last, IEnumerable<string> now, IReadOnlyList<RowRule>? rules = null, IReadOnlyList<TargetField>? fields = null) => Next(last, now, rules, fields).Reasons;

    /// <summary>The run too, for the month after.</summary>
    public static (IReadOnlyList<CheckReason> Reasons, DeliveryRun Run) Next(DeliveryRun last, IEnumerable<string> now, IReadOnlyList<RowRule>? rules = null, IReadOnlyList<TargetField>? fields = null)
    {
        var (run, pass) = Run(now, rules, last.Articles, fields);
        return (pass.Compare(last, run, run.Basis, "Falkner", Today), run);
    }

    /// <param name="fields">Another target. What it has beyond <see cref="Fields"/> nobody has filled.</param>
    public static (DeliveryRun Run, RunPass Pass) Run(IEnumerable<string> rows, IReadOnlyList<RowRule>? rules = null, ArticleSample? last = null, IReadOnlyList<TargetField>? fields = null)
    {
        var columns = Headings.Split(';');
        var profile = new Profile
        {
            Fields = [new FieldMapping("brand") { Steps = [new FixedValue("Falkner")] }, .. columns.Select(name => new FieldMapping(name, name) { Steps = name == "price" ? [new FirstNumber()] : [] })],
            ResultRules = rules ?? [],
        };
        var input = new RunInput(profile, fields ?? Fields, new Dictionary<string, RuleContent>(), new Dictionary<string, string>(), [new RunOutput("o", "Webshop", new Output("{lieferant}", new CsvFormat()) { AllOtherFields = true })], []) { Prices = ["price"] };
        using var table = SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes(Headings + "\n" + string.Join('\n', rows))), "x.csv");
        var pass = new RunPass(table, input, _ => { }, last);
        pass.Count();
        var run = new DeliveryRun { Input = input, Seen = input.Seen(), Basis = input.Basis() };
        pass.Fill(run);
        return (run, pass);
    }

    public static IEnumerable<string> Rows(int count, Func<int, string>? number = null, Func<int, string>? name = null, Func<int, string>? gtin = null, Func<int, decimal?>? price = null, Func<int, string>? pack = null, Func<int, string>? cell = null,
        Func<int, string>? stock = null, Func<int, string>? colour = null, Func<int, string>? currency = null, Func<int, string>? offer = null, Func<int, string>? valid = null) =>
        Enumerable.Range(1, count).Select(i => string.Join(';', number?.Invoke(i) ?? $"FK-{i}", name?.Invoke(i) ?? $"Ordner {i}", gtin?.Invoke(i) ?? Gtin(i), cell?.Invoke(i) ?? Written(price is null ? Price(i) : price(i)), pack?.Invoke(i) ?? "10",
            stock?.Invoke(i) ?? "", colour?.Invoke(i) ?? "rot", currency?.Invoke(i) ?? "EUR", offer?.Invoke(i) ?? "", valid?.Invoke(i) ?? ""));

    public static decimal Price(int i) => 1.25m + (i % 40);

    public static string? Written(decimal? price) => price?.ToString("0.00", CultureInfo.GetCultureInfo("de"));

    /// <summary>With the right check digit.</summary>
    public static string Gtin(int i)
    {
        var digits = (400_638_100_000 + i).ToString(CultureInfo.InvariantCulture);
        return digits + ((10 - (digits.Select((digit, place) => (digit - '0') * (place % 2 == 0 ? 1 : 3)).Sum() % 10)) % 10);
    }

    public static string Only(CheckCode code, IReadOnlyList<CheckReason> reasons)
    {
        Assert.Equal([code], reasons.Select(reason => reason.Code));
        return Text(code, reasons);
    }

    public static string Text(CheckCode code, IReadOnlyList<CheckReason> reasons)
    {
        var reason = reasons.Single(reason => reason.Code == code);
        Assert.DoesNotContain('{', reason.Text("en"));
        return reason.Text("de");
    }
}
