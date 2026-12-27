using MatTransform.Core;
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

    [Fact]
    public void A_step_is_tried_at_its_place_with_values_that_differ()
    {
        var values = RuleProbe.Lines("x1 €\nx1 €\n\nx2 €\nx3 €\nx4 €");
        var added = RuleProbe.Try([new CutOff(Side.Start, 1), new RemoveText("€") { Off = true }, new ReadNumber(NumberStyle.German)], 1, RuleStage.Field, values);
        Assert.Equal(["„1 €“", "leer", "„2 €“", "„3 €“"], added.Select(value => EngineText.Of("de", value.Before.Value)));
        Assert.Equal("1", added[0].After.Value.AsText()); // also while it is switched off, and without what stands behind it
    }

    /// <summary>A small rule once filled the memory: each step makes 500 characters of one, for each of 100 lines, and all of them were kept.</summary>
    [Fact]
    public void A_rule_that_blows_up_its_values_is_told_off_and_little_of_it_is_kept()
    {
        var blowUp = new ReplaceText("a", new string('a', 500));
        var lines = Enumerable.Repeat(new string('a', 49), 100).ToList();
        var probed = RuleProbe.Run([blowUp, blowUp, blowUp], RuleStage.Field, lines);
        Assert.All(probed, value => Assert.Equal(ProblemCode.TooLong, value.After.Problem?.Code));
        Assert.StartsWith("„aaa", EngineText.Of("de", probed[0].After.Problem!), StringComparison.Ordinal);

        Step[] back = [blowUp, .. Enumerable.Range(0, 298).Select(at => new ChangeCase(at % 2 == 0 ? LetterCase.Upper : LetterCase.Lower))];
        Assert.All(RuleProbe.Run(back, RuleStage.Field, lines).SelectMany(value => value.Steps), step => Assert.InRange(step!.Value.Value.AsText().Length, 1_000, 1_001));
    }

    [Fact]
    public void Each_step_is_found_in_the_catalog_again()
    {
        foreach (var offer in StepCatalog.For(RuleStage.Field, inFile: true))
        {
            Assert.Same(offer, StepCatalog.Of(offer.Step with { Off = true }));
        }

        Assert.Equal("RemoveText", StepCatalog.Of(new RemoveText("anything")).Key);
        Assert.DoesNotContain(StepCatalog.For(RuleStage.Field), offer => offer.Step is SavedSteps or AppendColumn or WhenEmptyColumn or FixedValue); // a saved rule knows no file
    }
}
