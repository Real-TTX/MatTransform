using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;

namespace MatTransform.Tests.Core.Targets;

public sealed class UsesTests
{
    private static readonly TargetOutput[] Outputs = [Output("Webshop", ["nr", "ek"]), Output("Kasse", ["ek"]), Output("Archiv", ["nr"], all: true)];

    [Fact]
    public void A_field_knows_the_files_that_have_it()
    {
        Assert.Equal(["Webshop", "Kasse", "Archiv"], Uses.OutputsOf("ek", Outputs).Select(output => output.Name));
        Assert.Equal(["Archiv"], Uses.OutputsOf("andere", Outputs).Select(output => output.Name));
        Assert.Equal(["Kasse"], Uses.OnlyFieldOf("ek", Outputs).Select(output => output.Name));
        Assert.Empty(Uses.OnlyFieldOf("nr", Outputs));
        Assert.Equal(["nr"], Outputs[0].Content.Without("ek").Fields);
    }

    [Fact]
    public void A_rule_knows_the_rules_that_contain_it()
    {
        SavedRule[] rules =
        [
            new() { Key = "a", Name = "A", Content = new RuleContent([new TidySpaces()]) }, new() { Key = "b", Name = "B", Content = new RuleContent([new DigitsOnly(), new SavedSteps("a")]) },
            new() { Key = "c", Name = "C", Content = new RuleContent(Row: new SavedRowRule("a")) }, new() { Key = "d", Name = "D", Content = new RuleContent(Row: new FillFromAbove("a")) },
        ];
        Assert.Equal(["B", "C"], Uses.RulesOf("a", rules).Select(rule => rule.Name));
        Assert.Empty(Uses.RulesOf("b", rules));
    }

    private static TargetOutput Output(string name, string[] fields, bool all = false) => new() { Name = name, Content = new Output(name, new CsvFormat()) { Fields = fields, AllOtherFields = all } };
}
