using System.Text.Json;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Documents;

/// <summary>What is written down is read back as it was.</summary>
public sealed class DocumentTests
{
    private static readonly TargetField Price = new("price123", "Preis", "price", FieldType.Money);

    [Fact]
    public void Every_step_rule_and_format_comes_back_as_it_was()
    {
        Assert.Empty(Examples.Missing());
        Assert.All(Examples.Steps, step => Same(new RuleContent([step])));
        Assert.All(Examples.Rules, rule => Same(new RuleContent(Row: rule)));
        Assert.All(Examples.Formats, format => Same(new Output("Webshop", format) { Fields = ["price123"] }));
        Assert.All(Examples.Formats, format => Same(new Output("Webshop", format) { Fields = ["price123"], AllOtherFields = true, FileName = "{datei}" }));
    }

    [Fact]
    public void Fields_and_words_come_back_as_they_were()
    {
        Same(FieldList.Empty);
        Same(new FieldList([new FieldRow(Price, FieldGroup.Prices), new FieldRow(Price with { Id = "other", Required = true, Minimum = 0.010m, Maximum = 100 }, FieldGroup.Stock, "Eine\nZeile mehr")]));
        Same(WordList.New);
        Same(new WordList([new WordRow("w1", new WordEntry("EK*", "price123")), new WordRow("w2", new WordEntry("VK1", "price123"), "Falkner"), .. WordList.New.Rows]));
    }

    [Theory]
    [InlineData("""{"rows":[],"rows":[]}""")]
    [InlineData("""{"rows":null}""")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[1")]
    [InlineData("""{"rows":[{"field":{"id":"a","name":null,"technicalName":"a","type":"text"},"group":"prices"}]}""")]
    public void Something_else_is_refused(string text) => Assert.Throws<JsonException>(() => EngineJson.Read<FieldList>(text));

    [Fact]
    public void Whatever_the_database_cannot_hold_never_gets_there()
    {
        var text = EngineJson.Write(new RuleContent([new RemoveText("a\0b\uD800c\u0007")]));
        Assert.Equal("a b\uFFFDc ", Assert.IsType<RemoveText>(EngineJson.Read<RuleContent>(text).Steps![0]).Text);
    }

    [Fact]
    public void Two_parts_have_the_same_hash_only_when_nothing_differs()
    {
        var row = new FieldRow(Price, FieldGroup.Prices);
        Assert.Equal(EngineJson.HashOf(row), EngineJson.HashOf(EngineJson.Read<FieldRow>(EngineJson.Write(row))));
        Assert.Equal(5, new[] { row, row with { Description = "x" }, row with { Group = FieldGroup.Tiers }, row with { Field = Price with { Required = true } }, row with { Field = Price with { Minimum = 0 } } }.Select(EngineJson.HashOf).Distinct().Count());
        Assert.Equal("", EngineJson.HashOf<FieldRow>(null));
    }

    [Theory]
    [InlineData("Preis", "Preis")]
    [InlineData("a\tb\r\nc\rd", "a\tb\nc d")]
    [InlineData("Büro 😀", "Büro 😀")]
    public void A_text_keeps_what_can_be_kept(string text, string clean) => Assert.Equal(clean, CleanText.Of(text));

    [Fact]
    public void Half_a_character_becomes_the_sign_for_an_unknown_one() => Assert.Equal("\uFFFDx\uFFFD", CleanText.Of("\uDE00x\uD83D"));

    [Fact]
    public void What_was_typed_loses_the_blanks_at_its_ends()
    {
        Assert.Equal("a b", CleanText.Line(" a\nb\t "));
        Assert.Equal("a\nb", CleanText.Lines("\r\n a\r\nb \r\n"));
        Assert.Null(CleanText.Line(" \t"));
        Assert.Null(CleanText.Lines(null));
    }

    [Fact]
    public void A_long_text_is_cut_beside_a_character_and_not_within_one()
    {
        Assert.Equal("abc", CleanText.Cut("abc", 3));
        Assert.Equal("abc…", CleanText.Cut("abcd", 3));
        Assert.Equal("ab…", CleanText.Cut("ab😀d", 3));
    }

    [Fact]
    public void A_key_has_no_sign_that_can_be_mistaken_for_another()
    {
        var keys = Enumerable.Range(0, 1000).Select(_ => Keys.New()).ToList();
        Assert.Equal(1000, keys.Distinct().Count());
        Assert.All(keys, key => Assert.Matches("^[a-km-np-z2-9]{8}$", key));
    }

    private static void Same<T>(T document)
    {
        var text = EngineJson.Write(document);
        Assert.Equal(text, EngineJson.Write(EngineJson.Read<T>(text)));
    }
}
