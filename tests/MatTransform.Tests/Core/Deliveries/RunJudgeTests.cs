using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Deliveries;

/// <summary>What stops the files, and what somebody only has to look at.</summary>
public sealed class RunJudgeTests
{
    static RunJudgeTests() => AllTexts.Load();

    private static readonly Examined Good = new(10, [], [], [], 0, 2, [], AlwaysAsk: false, IsFirst: false);

    [Fact]
    public void Without_a_reason_nothing_is_said() => Assert.Empty(RunJudge.Of(Good));

    [Fact]
    public void What_leaves_something_out_blocks_and_comes_first()
    {
        var reasons = RunJudge.Of(Good with
        {
            Good = 0, MissingColumns = ["EK"], MissingRules = ["Preise"], GoneFields = ["Farbe"], DamagedCharacters = 3, Outputs = 0, Broken = [new BrokenOutput("Kasse", OutputProblem.PathMissing, "x")], AlwaysAsk = true, IsFirst = true,
        });
        Assert.Equal([CheckCode.ColumnsMissing, CheckCode.RulesMissing, CheckCode.NoOutput, CheckCode.OutputBroken, CheckCode.FieldsGone, CheckCode.DamagedCharacters, CheckCode.AlwaysAsk, CheckCode.FirstTime], reasons.Select(reason => reason.Code));
        Assert.Equal([true, true, true, true, false, false, false, false], reasons.Select(reason => reason.Blocks));
        Assert.All(reasons, reason => Assert.All(Languages.All, language => Assert.DoesNotContain('{', reason.Text(language))));
        Assert.Equal("Die Spalte „EK“ fehlt in der Datei.", reasons[0].Text("de"));
    }

    [Fact]
    public void A_list_without_a_good_row_does_not_go_out() => Assert.True(Assert.Single(RunJudge.Of(Good with { Good = 0 })).Blocks);

    [Fact]
    public void Every_reason_has_a_sentence()
    {
        foreach (var code in Enum.GetValues<CheckCode>())
        {
            CheckReason reason = code switch
            {
                CheckCode.Unreadable => CheckReason.Of(new DeliveryReason(FileTrouble.TooSlow)),
                CheckCode.OutputBroken => new(code, "Kasse", OutputProblem.PathMissing.ToString(), "x"),
                CheckCode.OtherLists or CheckCode.KnownLists => new(code, "Preise", "Hinweise"),
                _ => new(code, "1"),
            };
            Assert.All(Languages.All, language => Assert.EndsWith(".", reason.Text(language), StringComparison.Ordinal));
        }
    }
}
