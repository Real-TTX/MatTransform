using System.Globalization;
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
            Assert.All(Languages.All, language => Assert.Equal(Text(step with { Off = false }), Text(StepInput.Of(language, step).Read(language))));
        }
    }

    [Fact]
    public void Every_offer_can_be_found_again()
    {
        var offers = StepCatalog.For(RuleStage.Field);
        Assert.Equal(offers.Count, offers.Select(offer => offer.Key).Distinct().Count());
        Assert.All(offers, offer => Assert.Same(offer, StepCatalog.Find(offer.Key)));
        Assert.All(offers.Where(offer => offer.Ready), offer => Assert.Equal(Text(offer.Step), Text(StepInput.Of("de", offer.Step).Read("de"))));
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
        Refused("Rule.ColumnMissing", "Column", new StepInput { Kind = "AppendColumn" });
        Refused("Rule.ColumnMissing", "Column", new StepInput { Kind = "WhenEmptyColumn" });
        Refused("Rule.WhichRule", "Rule", new StepInput { Kind = "SavedSteps" });
        Assert.Throws<NotFoundException>(() => new StepInput().Read("de"));
    }

    [Fact]
    public void Blanks_count_where_somebody_may_mean_them()
    {
        Assert.Equal(new RemoveText(" "), new StepInput { Kind = "RemoveText", Text = " " }.Read("de"));
        Assert.Equal(new ReplaceText("- ", " "), new StepInput { Kind = "ReplaceText", Text = "- ", With = " " }.Read("de"));
        Assert.Equal(new EmptyWhen("n. v."), new StepInput { Kind = "EmptyWhen", Text = " n. v. " }.Read("de"));
    }

    [Fact]
    public void Lines_of_a_word_list_that_are_empty_are_left_out()
    {
        var words = Assert.IsType<Translate>(new StepInput { Kind = "Translate", From = ["A", "", " B "], To = ["a", "nichts"] }.Read("de")).Words;
        Assert.Equal([new WordPair("A", "a"), new WordPair("B", "")], words);
    }

    [Fact]
    public void Numbers_are_shown_and_read_in_the_language_of_the_person()
    {
        var step = new Calculate(Calculation.Times, 1234.5m);
        Assert.Equal(("1234,5", "1234.5"), (StepInput.Of("de", step).By, StepInput.Of("en", step).By));
        Assert.Equal(step, new StepInput { Kind = "Calculate", By = "1.234,50" }.Read("de"));
        Assert.Equal(step, new StepInput { Kind = "Calculate", By = "1,234.50" }.Read("de"));
    }

    /// <summary>Whoever opened a factor of 1.125 in English and saved it once had 1125 afterwards.</summary>
    [Theory]
    [InlineData("1.125")]
    [InlineData("1234.5")]
    [InlineData("0.0005")]
    [InlineData("-3.001")]
    [InlineData("12345.678")]
    [InlineData("0.0000000000001")]
    [InlineData("0.0000000000000000000000000001")]
    [InlineData("79228162514264337593543950335")]
    public void Opening_and_saving_keeps_every_number(string number)
    {
        var value = decimal.Parse(number, CultureInfo.InvariantCulture);
        foreach (var language in Languages.All)
        {
            Assert.Equal(new Calculate(Calculation.Times, value), StepInput.Of(language, new Calculate(Calculation.Times, value)).Read(language));
            Assert.Equal(new KeepBetween(value, value), StepInput.Of(language, new KeepBetween(value, value)).Read(language));
        }
    }

    [Fact]
    public void One_number_that_means_two_things_is_read_in_the_language_of_the_person()
    {
        var form = new StepInput { Kind = "Calculate", By = "1.125" };
        Assert.Equal((new Calculate(Calculation.Times, 1125), new Calculate(Calculation.Times, 1.125m)), (form.Read("de"), form.Read("en")));
        Assert.Equal(new Calculate(Calculation.Times, 12.5m), (form with { By = "12,5" }).Read("en"));
    }

    [Fact]
    public void What_is_still_to_be_typed_is_not_wrong_yet()
    {
        Assert.All(
            [new StepInput { Kind = "PutInFront", Text = "" }, new StepInput { Kind = "RoundTo" }, new StepInput { Kind = "KeepBetween" }, new StepInput { Kind = "Translate" }, new StepInput { Kind = "Calculate" }],
            form => Assert.True(Assert.Throws<RuleException>(() => form.Read("de")).OnlyMissing));
        Assert.All(
            [new StepInput { Kind = "RoundTo", Places = "11" }, new StepInput { Kind = "Calculate", By = "viel" }],
            form => Assert.False(Assert.Throws<RuleException>(() => form.Read("de")).OnlyMissing));
    }

    private static string Text(Step step) => EngineJson.Write(step);

    private static void Refused(string key, string field, StepInput form)
    {
        var refused = Assert.Throws<RuleException>(() => form.Read("de"));
        Assert.Equal((key, field), (refused.Key, refused.Field));
    }
}
