using MatTransform.Core.Rights;

namespace MatTransform.Tests.Core;

public sealed class RightsTests
{
    [Theory]
    [InlineData(AppRole.Viewer)]
    [InlineData(AppRole.Checker, Right.Deliver)]
    [InlineData(AppRole.Editor, Right.Deliver, Right.EditProfiles)]
    [InlineData(AppRole.Administrator, Right.Deliver, Right.EditProfiles, Right.Manage)]
    public void Every_role_may_do_what_the_one_below_it_may_and_one_thing_more(AppRole role, params Right[] rights) =>
        Assert.Equal(rights, Enum.GetValues<Right>().Where(right => role.Has(right)));

    [Fact]
    public void A_role_that_does_not_exist_may_do_nothing() => Assert.DoesNotContain(Enum.GetValues<Right>(), right => ((AppRole)99).Has(right) || ((AppRole)(-1)).Has(right));
}
