using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Rules;

public sealed class StepInputTests
{
    [Fact]
    public void Every_step_that_can_be_added_goes_through_its_form_and_comes_back_as_it_was()
    {
        foreach (var step in Examples.Steps.Where(step => StepCatalog.Allows(RuleStage.Field, step)))
        {
            Assert.All(Languages.All, language => Assert.Equal(Text(step with { Off = false }), Text(StepInput.Of(language, step).Read())));
        }
    }

    [Fact]
    public void Every_offer_can_be_found_again()
    {
        var offers = StepCatalog.For(RuleStage.Field);
        Assert.Equal(offers.Count, offers.Select(offer => offer.Key).Distinct().Count());
        Assert.All(offers, offer => Assert.Same(offer, StepCatalog.Find(offer.Key)));
        Assert.All(offers.Where(offer => offer.Ready), offer => Assert.Equal(Text(offer.Step), Text(StepInput.Of("de", offer.Step).Read())));
        Assert.Null(StepCatalog.Find("SavedSteps"));
        Assert.DoesNotContain(StepCatalog.For(RuleStage.Shared), offer => offer.Key == "ReadNumber.German");
    }

    [Fact]
    public void A_step_goes_where_it_does_something()
    {
        IReadOnlyList<Step> steps = [new TidySpaces(), new ReadNumber(NumberStyle.German), new Calculate(Calculation.Times, 2)];
        Assert.Equal(["TidySpaces", "RemoveText", "ReadNumber", "Calculate"], Names(StepCatalog.Add(steps, new RemoveText("€"))));
        Assert.Equal(["TidySpaces", "EmptyWhen", "ReadNumber", "Calculate"], Names(StepCatalog.Add(steps, new EmptyWhen("n. v."))));
        Assert.Equal(["TidySpaces", "Translate", "ReadNumber", "Calculate"], Names(StepCatalog.Add(steps, new Translate([]))));
        Assert.Equal(["TidySpaces", "ReadNumber", "Calculate", "RoundTo"], Names(StepCatalog.Add(steps, new RoundTo(2))));
        Assert.Equal(["TidySpaces", "ReadNumber", "Calculate", "WhenEmpty"], Names(StepCatalog.Add(steps, new WhenEmpty("0"))));
        Assert.Equal(["RemoveText"], Names(StepCatalog.Add([], new RemoveText("€"))));

        static IEnumerable<string> Names(IEnumerable<Step> steps) => steps.Select(step => step.GetType().Name);
    }

    [Fact]
    public void What_is_missing_is_asked_for_at_its_field()
    {
        Refused("Rule.WhichCharacter", "Text", new StepInput { Kind = "RemoveText" });
        Refused("Rule.WhatToReplace", "Text", new StepInput { Kind = "ReplaceText", With = "x" });
        Refused("Rule.ValueMissing", "Text", new StepInput { Kind = "PutInFront", Text = "" });
        Refused("Rule.ValueMissing", "Text", new StepInput { Kind = "EmptyWhen", Text = " " });
        Refused("Rule.ValueMissing", "Text", new StepInput { Kind = "WhenEmpty" });
        Refused("Rule.ValueMissing", "By", new StepInput { Kind = "Calculate" });
        Refused("Rule.NotANumber", "By", new StepInput { Kind = "Calculate", By = "viel" });
        Refused("Rule.DivideByZero", "By", new StepInput { Kind = "Calculate", Calculation = Calculation.DividedBy, By = "0,0" });
        Refused("Rule.Between", "Count", new StepInput { Kind = "CutOff", Count = "0" });
        Refused("Rule.Between", "Places", new StepInput { Kind = "RoundTo", Places = "1,5" });
        Refused("Rule.LimitMissing", "Minimum", new StepInput { Kind = "KeepBetween", Minimum = " " });
        Refused("Rule.BelowMinimum", "Maximum", new StepInput { Kind = "KeepBetween", Minimum = "2", Maximum = "1" });
        Refused("Rule.NoWords", "From", new StepInput { Kind = "Translate", From = ["", null], To = ["x"] });
        Refused("Rule.TooLong", "Text", new StepInput { Kind = "RemoveText", Text = new string('x', 501) });
        Assert.Throws<NotFoundException>(() => new StepInput { Kind = "AppendColumn" }.Read());
        Assert.Throws<NotFoundException>(() => new StepInput().Read());
    }

    [Fact]
    public void Blanks_count_where_somebody_may_mean_them()
    {
        Assert.Equal(new RemoveText(" "), new StepInput { Kind = "RemoveText", Text = " " }.Read());
        Assert.Equal(new ReplaceText("- ", " "), new StepInput { Kind = "ReplaceText", Text = "- ", With = " " }.Read());
        Assert.Equal(new EmptyWhen("n. v."), new StepInput { Kind = "EmptyWhen", Text = " n. v. " }.Read());
    }

    [Fact]
    public void Lines_of_a_word_list_that_are_empty_are_left_out()
    {
        var words = Assert.IsType<Translate>(new StepInput { Kind = "Translate", From = ["A", "", " B "], To = ["a", "nichts"] }.Read()).Words;
        Assert.Equal([new WordPair("A", "a"), new WordPair("B", "")], words);
    }

    [Fact]
    public void Numbers_are_shown_and_read_in_the_language_of_the_person()
    {
        var step = new Calculate(Calculation.Times, 1234.5m);
        Assert.Equal(("1234,5", "1234.5"), (StepInput.Of("de", step).By, StepInput.Of("en", step).By));
        Assert.Equal(step, new StepInput { Kind = "Calculate", By = "1.234,50" }.Read());
        Assert.Equal(step, new StepInput { Kind = "Calculate", By = "1,234.50" }.Read());
    }

    private static string Text(Step step) => EngineJson.Write(step);

    private static void Refused(string key, string field, StepInput form)
    {
        var refused = Assert.Throws<RuleException>(form.Read);
        Assert.Equal((key, field), (refused.Key, refused.Field));
    }
}
