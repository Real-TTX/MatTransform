using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Rules;

public sealed class RuleProbeTests
{
    private static readonly Step[] Price = [new RemoveText("€"), new EmptyWhen("auf Anfrage"), new ReadNumber(NumberStyle.German), new RoundTo(2)];

    static RuleProbeTests() => AllTexts.Load();

    [Fact]
    public void Each_line_has_its_answer_and_an_empty_one_between_stays_empty()
    {
        var probed = RuleProbe.Run(Price, RuleStage.Field, RuleProbe.Lines("1.249,005 €\r\n\r\nauf Anfrage\r\nabc\r\n\r\n"));
        Assert.Equal(["1.249,005 €", "", "auf Anfrage", "abc"], probed.Select(value => value.Before));
        Assert.Equal(["1.249,01", "leer", "leer", "leer"], probed.Select(value => EngineText.Of("de", value.After.Value)));
        Assert.Equal([null, null, null, ProblemCode.NotANumber], probed.Select(value => value.After.Problem?.Code));
    }

    [Fact]
    public void Behind_each_step_stands_what_it_has_made()
    {
        var value = RuleProbe.Run([new RemoveText("€"), new TidySpaces { Off = true }, new ReadNumber(NumberStyle.German), new Calculate(Calculation.DividedBy, 1000)], RuleStage.Field, ["1.249,50 €"])[0];
        Assert.Equal(["„1.249,50“", "", "1.249,5", "1,2495"], value.Steps.Select(step => step is { } outcome ? EngineText.Of("de", outcome.Value) : ""));
        var broken = RuleProbe.Run(Price, RuleStage.Field, ["abc"])[0];
        Assert.Equal(ProblemCode.NotANumber, broken.Steps[2]!.Value.Problem!.Code);
        Assert.Null(broken.Steps[3]);
    }

    [Fact]
    public void A_rule_for_all_text_fields_is_tried_the_same_way()
    {
        var probed = RuleProbe.Run([new TidySpaces(), new ChangeCase(LetterCase.Upper)], RuleStage.Shared, ["  Ordner  blau ", "x"]);
        Assert.Equal(["ORDNER BLAU", "X"], probed.Select(value => value.After.Value.AsText()));
        Assert.Equal("Ordner blau", probed[0].Steps[0]!.Value.Value.AsText());
    }

    [Fact]
    public void Without_steps_a_value_stays_and_without_values_there_is_nothing()
    {
        Assert.Equal("abc", RuleProbe.Run([], RuleStage.Field, ["abc"])[0].After.Value.AsText());
        Assert.Empty(RuleProbe.Run(Price, RuleStage.Field, []));
        Assert.Empty(RuleProbe.Lines(null));
        Assert.Equal(["", " a"], RuleProbe.Lines("\n a\n"));
        Assert.Equal(100, RuleProbe.Lines(string.Concat(Enumerable.Repeat("x\n", 500))).Count);
    }
}
