using MatTransform.Core;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;

namespace MatTransform.Tests.Core.Rules;

/// <summary>A click means a step, wherever that stands by the time the click arrives.</summary>
public sealed class StepKeysTests
{
    private static readonly Step[] Steps = [new TidySpaces(), new RemoveText("€"), new RoundTo(2)];

    [Fact]
    public void A_step_keeps_its_key_wherever_it_stands_and_when_it_is_switched_off()
    {
        var keys = StepKeys.Of(Steps);
        Assert.Equal(3, keys.Distinct().Count());
        Assert.Equal([keys[2], keys[0], keys[1]], StepKeys.Of([Steps[2], Steps[0] with { Off = true }, Steps[1]]));
        Assert.Equal(1, StepKeys.Find([Steps[2], Steps[0]], keys[0]));
        Assert.Throws<ConflictException>(() => StepKeys.Find([Steps[2]], keys[0]));
        Assert.Throws<ConflictException>(() => StepKeys.Find(Steps, null));
    }

    [Fact]
    public void Two_equal_steps_have_two_keys()
    {
        var keys = StepKeys.Of([Steps[0], Steps[1], Steps[0]]);
        Assert.Equal(3, keys.Distinct().Count());
        Assert.Equal(2, StepKeys.Find([Steps[0], Steps[1], Steps[0]], keys[2]));
    }

    [Fact]
    public void An_order_holds_when_a_step_is_gone_and_not_when_there_is_another_one()
    {
        var keys = StepKeys.Of(Steps);
        Assert.Equal([2, 0, 1], StepKeys.Order(Steps, [keys[2], keys[0], keys[1]]));
        Assert.Equal([1, 0], StepKeys.Order([Steps[0], Steps[2]], [keys[2], keys[1], keys[0]]));
        Assert.Throws<ConflictException>(() => StepKeys.Order([.. Steps, new DigitsOnly()], keys));
        Assert.Throws<ConflictException>(() => StepKeys.Order(Steps, [keys[0], keys[0], keys[1]]));
    }
}
