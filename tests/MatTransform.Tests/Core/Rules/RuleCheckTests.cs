using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Rules;

public sealed class RuleCheckTests
{
    static RuleCheckTests() => AllTexts.Load();

    [Fact]
    public void A_rule_needs_steps_and_no_rule_for_rows()
    {
        Refused("Rule.NoSteps", new RuleContent());
        Refused("Rule.NoSteps", new RuleContent([]));
        Refused("Rule.NoSteps", new RuleContent([new TidySpaces()], new FillFromAbove("Gruppe")));
        Refused("Rule.TooManySteps", new RuleContent([.. Enumerable.Repeat(new TidySpaces(), 301)]));
        Assert.Single(RuleCheck.Demand(new RuleContent([new TidySpaces { Off = true }]), RuleStage.Shared, "de").Steps!);
    }

    [Fact]
    public void A_step_that_does_nothing_here_is_refused()
    {
        Refused("Step.Idle", new RuleContent([new AppendColumn("Farbe", " ")]));
        Refused("Step.Idle", new RuleContent([new WhenEmptyColumn("EK 2")]));
        Refused("Rule.StepNotHere", new RuleContent([new FixedValue("EUR")]));
        Refused("Rule.StepNotHere", new RuleContent([new SavedSteps("tidytext")]));
        Refused("Rule.StepNotHere", new RuleContent([null!]));
        Assert.Equal("Zahl lesen, deutsch", Refused("Rule.NotForAll", new RuleContent([new TidySpaces(), new ReadNumber(NumberStyle.German)]), RuleStage.Shared).Values.Single());
    }

    [Fact]
    public void What_the_form_of_a_step_refuses_the_rule_refuses_too()
    {
        Refused("Rule.DivideByZero", new RuleContent([new Calculate(Calculation.DividedBy, 0)]));
        Refused("Rule.WhichCharacter", new RuleContent([new RemoveText("")]));
        Refused("Rule.NoWords", new RuleContent([new Translate([null!])]));
        Refused("Rule.LimitMissing", new RuleContent([new KeepBetween()]));
    }

    /// <summary>A profile switches a rule off for itself. The rule that others use too must not be off with it: nobody would see why it does nothing.</summary>
    [Fact]
    public void A_rule_that_is_switched_off_is_kept_switched_on()
    {
        foreach (var stage in new[] { RuleStage.Rows, RuleStage.Result })
        {
            Assert.Equal(new RuleContent(Row: new DropRepeated("sku", Occurrence.Last)), RuleCheck.Demand(new RuleContent(Row: new DropRepeated("sku", Occurrence.Last) { Off = true }), stage, "de"));
        }
    }

    private static RuleException Refused(string key, RuleContent content, RuleStage stage = RuleStage.Field)
    {
        var refused = Assert.Throws<RuleException>(() => RuleCheck.Demand(content, stage, "de"));
        Assert.Equal(key, refused.Key);
        return refused;
    }
}
