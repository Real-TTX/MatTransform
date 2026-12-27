using System.Reflection;
using System.Text.Json.Serialization;
using MatTransform.Core;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Rules;

/// <summary>The rules for whole rows: what can be chosen, what a form makes of it, and what they are called.</summary>
public sealed class RowRuleInputTests
{
    static RowRuleInputTests() => AllTexts.Load();

    private static readonly RowRule[] Rows = [Drop("EK", Comparison.IsEmpty), new KeepWhen(new Condition("Status", Comparison.Is, "1,125")), new ReportWhen(new Condition("EK", Comparison.IsGreater, "1125")), new FillFromAbove("Gruppe"), new DropRepeated("Nr", Occurrence.First), new ReportHigher(["EK", "Netto"], "UVP"), new SavedRowRule("key")];
    private static readonly RowRule[] Result = [Drop("price", Comparison.IsLess, "1,125"), new KeepWhen(new Condition("price", Comparison.IsNot, "2,5")), new DropRepeated("sku", Occurrence.Last), new SortTiers([new Tier("q1", "p1"), new Tier("q2", "p2")]), new ReportHigher(["p1"], "price"), new SavedRowRule("key")];

    [Fact]
    public void Every_rule_of_the_engine_can_be_added()
    {
        var all = typeof(RowRule).GetCustomAttributes<JsonDerivedTypeAttribute>().Select(one => one.DerivedType.Name).Where(name => !name.Contains("CSharp", StringComparison.Ordinal)).Order();
        Assert.Equal(all, new[] { RuleStage.Rows, RuleStage.Result }.SelectMany(stage => RowCatalog.For(stage, inFile: true)).Select(offer => offer.Key).Distinct().Order());
        Assert.DoesNotContain(RowCatalog.For(RuleStage.Rows), offer => offer.Rule is SavedRowRule); // a saved rule cannot name another one
        Assert.Null(RowCatalog.Find(nameof(FillFromAbove), RuleStage.Result, inFile: true));
        Assert.Null(RowCatalog.Find(nameof(SortTiers), RuleStage.Rows, inFile: true));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void What_is_opened_and_sent_again_is_the_same_rule(string language)
    {
        Assert.All(Rows, rule => Same(rule, RuleStage.Rows));
        Assert.All(Result, rule => Same(rule, RuleStage.Result));

        void Same(RowRule rule, RuleStage stage)
        {
            var form = RowRuleInput.Fill(language, rule, TypeOf(stage));
            Assert.Equal(EngineJson.Write(rule), EngineJson.Write(form.Read(stage, language, TypeOf(stage))));
        }
    }

    [Fact]
    public void A_number_means_what_the_person_has_typed()
    {
        Assert.Equal(("1125", "1,125"), (Typed("1.125", "de", RuleStage.Result), Typed("1.125", "en", RuleStage.Result)));
        Assert.Equal(("1125", "1,125"), (Typed("1.125", "de", RuleStage.Rows), Typed("1.125", "en", RuleStage.Rows)));
        Assert.Equal("2027-12-31", Typed("12/31/2027", "en", RuleStage.Rows));

        static string Typed(string value, string language, RuleStage stage) => Stored(value, language, stage, "price", Comparison.IsLess);
    }

    /// <summary>Whether something is 1,250 or more than 1,250: it is the same number.</summary>
    [Theory]
    [InlineData("1,250", "1250", "1250", "1250")]
    [InlineData("1,250", "1,250", "1,25", "1,25", "de")]
    [InlineData("1.125", "1,125", "1,125", null)]
    [InlineData("1.125", "1.125", "1125", "1125", "de")]
    [InlineData("1,250 g", "1250 g", "1250 g", "1250 g")]
    [InlineData("3/4/2027", "2027-03-04", "2027-03-04", "March 4, 2027")]
    [InlineData("12/31/2027", "2027-12-31", "2027-12-31", null)]
    [InlineData("1.10", "1.10", "1,1", null)]
    [InlineData("00042", "00042", "42", null)]
    [InlineData("1.249,00", "1.249,00", "1249", null)]
    public void Every_comparison_reads_a_typed_value_the_same_way(string typed, string same, string more, string? readAs, string language = "en")
    {
        foreach (var of in new[] { "Spalte", "sku" })
        {
            var stage = of == "sku" ? RuleStage.Result : RuleStage.Rows;
            Assert.Equal([same, same, more, typed], new[] { Comparison.Is, Comparison.IsNot, Comparison.IsGreater, Comparison.Contains }.Select(comparison => Stored(typed, language, stage, of, comparison)));
        }

        Assert.Equal((readAs, null), (ConditionValue.ReadAs(Comparison.Is, typed, language), ConditionValue.ReadAs(Comparison.StartsWith, typed, language)));
        Assert.Equal(new EmptyWhen(same), MatTransform.Core.Profiles.TypedValue.Store(new EmptyWhen(typed), null, language));
    }

    private static string Stored(string value, string language, RuleStage stage, string of, Comparison comparison) =>
        ((DropWhen)new RowRuleInput { Kind = nameof(DropWhen), Of = of, Comparison = comparison, Value = value }.Read(stage, language, TypeOf(stage))).Condition.Value;

    [Fact]
    public void What_is_missing_stands_at_its_field()
    {
        Refused("Rule.ColumnMissing", "Of", new() { Kind = nameof(DropWhen) });
        Refused("Rule.FieldMissing", "Of", new() { Kind = nameof(DropRepeated) }, RuleStage.Result);
        Refused("Rule.ValueMissing", "Value", new() { Kind = nameof(KeepWhen), Of = "EK", Comparison = Comparison.Is, Value = " " });
        Refused("Rule.NotANumber", "Value", new() { Kind = nameof(KeepWhen), Of = "EK", Comparison = Comparison.IsLess, Value = "viel" });
        Refused("Rule.ColumnMissing", "Than", new() { Kind = nameof(ReportHigher), From = ["EK"] });
        Refused("Rule.NoColumns", "From", new() { Kind = nameof(ReportHigher), From = ["UVP"], Than = "UVP" }); // it is never higher than itself
        Refused("Rule.WhichRule", "Rule", new() { Kind = nameof(SavedRowRule) });
        Refused("Rule.TiersMissing", "From", new() { Kind = nameof(SortTiers), From = ["q1", ""], To = ["p1", ""] }, RuleStage.Result);
        Refused("Rule.TierHalf", "From", new() { Kind = nameof(SortTiers), From = ["q1", "q2"], To = ["p1", ""] }, RuleStage.Result);
        Refused("Rule.TierTwice", "From", new() { Kind = nameof(SortTiers), From = ["q1", "q1"], To = ["p1", "p2"] }, RuleStage.Result);
        Refused("Rule.TooLong", "Of", new() { Kind = nameof(FillFromAbove), Of = new string('x', Limits.ColumnName + 1) });
        Assert.Throws<NotFoundException>(() => new RowRuleInput { Kind = "Anything" }.Read(RuleStage.Rows, "de", _ => null));

        static void Refused(string key, string field, RowRuleInput input, RuleStage stage = RuleStage.Rows)
        {
            var refused = Assert.Throws<RuleException>(() => input.Read(stage, "de", TypeOf(stage)));
            Assert.Equal((key, field), (refused.Key, refused.Field));
        }
    }

    [Fact]
    public void A_rule_has_a_sentence_with_the_names_that_people_know()
    {
        var terms = new RuleTerms(new Dictionary<string, RuleField> { ["price"] = new("Preis netto", FieldType.Money), ["sku"] = new("Bestellnummer", FieldType.Text), ["p1"] = new("Staffelpreis", FieldType.Money) }, new Dictionary<string, string> { ["key"] = "Ohne Preis" }, name => name);
        Assert.Equal("Doppelte weglassen, die letzte Zeile je „Bestellnummer“ behalten", terms.Sentence("de", Stage.Result, Result[2]));
        Assert.Equal("Leave out duplicates, keep the last row per “Bestellnummer”", terms.Sentence("en", Stage.Result, Result[2]));
        Assert.Equal("Zeile weglassen, wenn EK leer ist", terms.Sentence("de", Stage.Rows, Rows[0]));
        Assert.Equal("Leave out the row when Preis netto is less than 1.125", terms.Sentence("en", Stage.Result, Result[0]));
        Assert.Equal("Höhere Preise melden, wenn EK oder Netto höher als UVP ist", terms.Sentence("de", Stage.Rows, Rows[5]));
        Assert.Equal(("Ohne Preis", "Regel fehlt"), (terms.Sentence("de", Stage.Rows, Rows[6]), terms.Sentence("de", Stage.Rows, new SavedRowRule("gone"))));
        foreach (var language in Languages.All)
        {
            Assert.All(Rows, rule => Assert.DoesNotContain(['[', '{'], sign => terms.Sentence(language, Stage.Rows, rule).Contains(sign)));
            Assert.All(Result, rule => Assert.DoesNotContain(['[', '{'], sign => terms.Sentence(language, Stage.Result, rule).Contains(sign)));
        }
    }

    [Fact]
    public void The_tiers_of_the_sample_are_known() =>
        Assert.Equal([new Tier("tier2_qty", "tier2_price"), new Tier("tier3_qty", "tier3_price"), new Tier("tier4_qty", "tier4_price"), new Tier("tier5_qty", "tier5_price")], RowCatalog.TiersOf(MatTransform.Core.Seed.SampleTarget.Target("de").Fields));

    private static DropWhen Drop(string of, Comparison comparison, string value = "") => new(new Condition(of, comparison, value));

    private static Func<string, FieldType?> TypeOf(RuleStage stage) => id => stage == RuleStage.Rows ? null : id == "sku" ? FieldType.Text : FieldType.Money;
}
