using MatTransform.Core.Documents;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;

namespace MatTransform.Tests.Core.Targets;

public sealed class TargetEditTests
{
    private static readonly TargetEdit Start = new(
        new FieldList([Row("nr", "Nummer", FieldGroup.Article), Row("name", "Name", FieldGroup.Article), Row("ek", "Einkauf", FieldGroup.Prices), Row("lager", "Lager", FieldGroup.Stock)]),
        new WordList([Word("w1", "EK netto", "ek"), Word("w2", "Art, Nr", "nr"), .. WordList.New.Rows, Word("w3", "GTIN", "nr", "Falkner")]));

    [Fact]
    public void A_field_changes_and_everything_else_stays()
    {
        var (after, field) = Save("ek", Form("ek") with { Name = " Preis\tnetto ", Minimum = "0,01", Maximum = "1.000", Required = true });
        Assert.Equal(new TargetField("ek", "Preis netto", "ek", FieldType.Money) { Required = true, Minimum = 0.01m, Maximum = 1000 }, field.Field);
        Assert.Equal(["nr", "name", "ek", "lager"], after.Fields.Rows.Select(row => row.Field.Id));
        Assert.Equal(Start.Fields.Rows.Where(row => row.Field.Id != "ek"), after.Fields.Rows.Where(row => row.Field.Id != "ek"));
        Assert.Equal(Start.Words.Rows, after.Words.Rows);
    }

    [Fact]
    public void A_new_field_stands_at_the_end_of_its_group()
    {
        var (after, field) = Save(null, new FieldInput { Name = "Marke", TechnicalName = "brand", AlsoCalled = "Hersteller, Brand*, hersteller" });
        Assert.Equal(["nr", "name", field.Field.Id, "ek", "lager"], after.Fields.Rows.Select(row => row.Field.Id));
        Assert.Equal(["Hersteller", "Brand*"], after.Words.Of(field.Field.Id).Select(row => row.Word!.Word));
        Assert.Equal("samename", after.Words.Rows[2].Key); // the new ones go behind the old ones
    }

    [Fact]
    public void A_field_that_changes_its_group_moves_there()
    {
        Assert.Equal(["name", "ek", "nr", "lager"], Save("nr", Form("nr") with { Group = FieldGroup.Prices }).After.Fields.Rows.Select(row => row.Field.Id));
        Assert.Equal(["nr", "name", "lager", "ek"], Save("ek", Form("ek") with { Group = FieldGroup.Stock }).After.Fields.Rows.Select(row => row.Field.Id));
    }

    [Fact]
    public void Words_of_a_field_can_be_typed_with_it()
    {
        Assert.Equal("GTIN", Form("nr").AlsoCalled); // the one with a comma has its own page only
        var after = Save("nr", Form("nr") with { AlsoCalled = "gtin, SKU" }).After;
        Assert.Equal(["Art, Nr", "GTIN", "SKU"], after.Words.Of("nr").Select(row => row.Word!.Word));
        Assert.Equal("Falkner", after.Words.Find("w3")!.LearnedFrom);
        Assert.Equal(["Art, Nr"], Save("nr", Form("nr") with { AlsoCalled = " , " }).After.Words.Of("nr").Select(row => row.Word!.Word));
        Refused("Rule.WordTakenBy", "AlsoCalled", () => Save("nr", Form("nr") with { AlsoCalled = "ek NETTO" }), "ek NETTO", "Einkauf");
        Refused("Rule.WordMissing", "AlsoCalled", () => Save("nr", Form("nr") with { AlsoCalled = "*" }));
    }

    [Theory]
    [InlineData("", "x", "Rule.NameMissing", "Name")]
    [InlineData("Neu", " ", "Rule.TechnicalNameMissing", "TechnicalName")]
    [InlineData("NAME", "x", "Rule.NameTakenBy", "Name")]
    [InlineData("Neu", "Lager", "Rule.NameTakenBy", "TechnicalName")]
    [InlineData("Neu", "ab 2", "Rule.XmlName", "TechnicalName")]
    [InlineData("Neu", "2ab", "Rule.XmlName", "TechnicalName")]
    public void A_name_is_there_once(string name, string technical, string key, string field) =>
        Refused(key, field, () => Start.SaveField("ek", Form("ek") with { Name = name, TechnicalName = technical }, Start.SeenField("ek"), "de", xml: true));

    [Fact]
    public void Only_a_file_in_XML_is_strict_about_names() => Assert.Equal("2. Preis", Save("ek", Form("ek") with { TechnicalName = "2. Preis" }).Field.Field.TechnicalName);

    [Fact]
    public void Limits_are_numbers_in_their_order_and_only_there_for_numbers()
    {
        Refused("Rule.NotANumber", "Minimum", () => Save("ek", Form("ek") with { Minimum = "abc" }), "abc");
        Refused("Rule.BelowMinimum", "Maximum", () => Save("ek", Form("ek") with { Minimum = "5", Maximum = "4,99" }));
        Assert.Null(Save("ek", Form("ek") with { Type = FieldType.Text, Minimum = "abc", Maximum = "7" }).Field.Field.Maximum);
    }

    /// <summary>The form of a field once made 1125 out of a limit of 1.125 when it was opened and saved in English.</summary>
    [Fact]
    public void A_limit_stays_the_same_number_in_each_language()
    {
        foreach (var language in Languages.All)
        {
            var (after, saved) = Save("ek", Form("ek") with { Minimum = EngineText.Number(language, 0.0000000000001m), Maximum = EngineText.Number(language, 1.125m) }, language);
            Assert.Equal((0.0000000000001m, 1.125m), (saved.Field.Minimum, saved.Field.Maximum));
            Assert.Equal(saved, after.SaveField("ek", FieldInput.Of(saved, after.Words.Of("ek"), language), after.SeenField("ek"), language, xml: false).Field);
        }
    }

    [Fact]
    public void Two_fields_change_one_after_the_other_and_the_same_one_is_noticed()
    {
        var (seenOne, seenOther) = (Start.SeenField("ek"), Start.SeenField("nr"));
        var first = Start.SaveField("ek", Form("ek") with { Name = "Eins" }, seenOne, "de", false).After;
        var both = first.SaveField("nr", Form("nr") with { Name = "Zwei" }, seenOther, "de", false).After;
        Assert.Equal(["Zwei", "Name", "Eins", "Lager"], both.Fields.Rows.Select(row => row.Field.Name));
        Assert.Throws<ConflictException>(() => both.SaveField("ek", Form("ek"), seenOne, "de", false));
        Assert.Throws<ConflictException>(() => both.DeleteField("nr", seenOther));
        var moreWords = Start.SaveWord(null, new WordInput("Kosten", "ek"), "").After;
        Assert.Throws<ConflictException>(() => moreWords.SaveField("ek", Form("ek"), seenOne, "de", false)); // its form shows the words too
    }

    [Fact]
    public void Something_that_is_gone_is_a_conflict()
    {
        var after = Start.DeleteField("ek", Start.SeenField("ek"));
        Assert.Equal(["nr", "name", "lager"], after.Fields.Rows.Select(row => row.Field.Id));
        Assert.Equal(["w2", "samename", "w3"], after.Words.Rows.Select(row => row.Key));
        Assert.Throws<ConflictException>(() => after.SaveField("ek", Form("ek"), Start.SeenField("ek"), "de", false));
        Assert.Throws<ConflictException>(() => after.SaveField("ek", Form("ek"), "", "de", false));
        Assert.Throws<ConflictException>(() => after.DeleteField("ek", ""));
        Assert.Throws<ConflictException>(() => after.DeleteWord("w1", Start.SeenWord("w1")));
    }

    [Fact]
    public void Fields_are_sorted_within_their_group()
    {
        var after = Start.OrderFields(FieldGroup.Article, ["name", "nr"], Start.SeenOrder(FieldGroup.Article));
        Assert.Equal(["name", "nr", "ek", "lager"], after.Fields.Rows.Select(row => row.Field.Id));
        Assert.Throws<ConflictException>(() => after.OrderFields(FieldGroup.Article, ["nr", "name"], Start.SeenOrder(FieldGroup.Article)));
        foreach (var wrong in new[] { new[] { "nr" }, ["nr", "nr"], ["nr", "ek"], ["nr", "name", "ek"], ["nr", "name", "name"] })
        {
            Assert.Throws<ConflictException>(() => Start.OrderFields(FieldGroup.Article, wrong, Start.SeenOrder(FieldGroup.Article)));
        }
    }

    [Fact]
    public void A_new_word_stands_on_top_and_an_old_one_stays_where_it_is_and_belongs_to_whoever_has_changed_it()
    {
        var (after, added) = Start.SaveWord(null, new WordInput(" VK1 ", "ek"), "");
        Assert.Equal([added.Key, "w1", "w2", "samename", "w3"], after.Words.Rows.Select(row => row.Key));
        Assert.Equal("VK1", added.Word!.Word);
        var changed = Start.SaveWord("w3", new WordInput("EAN*", "nr"), Start.SeenWord("w3")).After;
        Assert.Equal(new WordRow("w3", new WordEntry("EAN*", "nr")), changed.Words.Rows[3]);
    }

    [Fact]
    public void A_word_is_there_once_and_leads_to_a_field()
    {
        Refused("Rule.WordTaken", "Column", () => Start.SaveWord(null, new WordInput("ek Netto", "nr"), ""));
        Refused("Rule.WordMissing", "Column", () => Start.SaveWord(null, new WordInput("**", "nr"), ""));
        Refused("Rule.FieldMissing", "Field", () => Start.SaveWord(null, new WordInput("VK1", "nichts"), ""));
        Assert.Equal("ek NETTO", Start.SaveWord("w1", new WordInput("ek NETTO", "ek"), Start.SeenWord("w1")).Word.Word!.Word);
    }

    [Fact]
    public void The_entry_for_all_fields_can_only_be_moved()
    {
        var after = Start.OrderWords(["samename", "w1", "w2", "w3"], Start.SeenOrderOfWords());
        Assert.Equal("samename", after.Words.Rows[0].Key);
        Assert.Throws<ConflictException>(() => Start.OrderWords(["w1", "w2", "w3"], Start.SeenOrderOfWords()));
        Assert.Throws<NotFoundException>(() => Start.DeleteWord("samename", Start.SeenWord("samename")));
        Assert.Throws<NotFoundException>(() => Start.SaveWord("samename", new WordInput("x", "nr"), Start.SeenWord("samename")));
    }

    private static (TargetEdit After, FieldRow Field) Save(string? key, FieldInput input, string language = "de") => Start.SaveField(key, input, Start.SeenField(key), language, xml: false);

    private static FieldInput Form(string key) => FieldInput.Of(Start.Fields.Find(key)!, Start.Words.Of(key), "de");

    private static FieldRow Row(string key, string name, FieldGroup group) => new(new TargetField(key, name, key, group == FieldGroup.Prices ? FieldType.Money : FieldType.Text), group);

    private static WordRow Word(string key, string word, string field, string? from = null) => new(key, new WordEntry(word, field), from);

    private static void Refused(string key, string field, Action act, params object[] values)
    {
        var refused = Assert.Throws<RuleException>(act);
        Assert.Equal((key, field), (refused.Key, refused.Field));
        if (values.Length > 0)
        {
            Assert.Equal(values, refused.Values);
        }
    }
}
