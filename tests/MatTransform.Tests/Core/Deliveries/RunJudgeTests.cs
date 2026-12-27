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
                CheckCode.OtherArticles or CheckCode.OtherNames => new(code, "1", "50", "Falkner"),
                CheckCode.NewFinding => new(code, "Preis netto", "1", "NotANumber", "x", ""),
                CheckCode.MoreFound => new(code, "Preis netto", "30", "2", "BelowMinimum", "1", "2"),
                CheckCode.FieldMissing or CheckCode.PriceHigher or CheckCode.PriceLower or CheckCode.PriceTimes or CheckCode.PricesUneven => new(code, "Preis netto", "12", "3"),
                _ => new(code, "1", "2"),
            };
            Assert.All(Languages.All, language =>
            {
                Assert.Matches("[.?]$", reason.Text(language));
                Assert.DoesNotContain("{", reason.Text(language), StringComparison.Ordinal);
            });
            Assert.Equal(1, new[] { reason.Blocks, reason.IsHint, reason.IsFormal, reason.IsOdd }.Count(is1 => is1));
        }
    }

    [Fact]
    public void A_list_goes_out_by_itself_only_when_nothing_speaks_against_it()
    {
        var go = RunOrder.Go("de");
        Assert.True(RunJudge.MayGo(go, [], []));
        Assert.False(RunJudge.MayGo(go, [], null)); // there is nothing to compare with
        Assert.False(RunJudge.MayGo(RunOrder.Judge("de"), [], [])); // a person has had it calculated
        Assert.False(RunJudge.MayGo(go with { Mode = RunMode.Write }, [], []));
        foreach (var code in Enum.GetValues<CheckCode>().Where(code => code is not (CheckCode.KnownLists or CheckCode.Unreadable or CheckCode.OutputBroken)))
        {
            CheckReason reason = new(code, "1", "2", "3");
            Assert.False(RunJudge.MayGo(go, [reason], []));
            Assert.Equal(reason.IsHint, RunJudge.MayGo(go, [reason], [reason])); // what the last list had as well is known, but only when it is a hint
        }

        Assert.True(RunJudge.MayGo(go, [new(CheckCode.KnownLists, "Preise", "Hinweise")], []));
    }

    [Fact]
    public void A_hint_is_known_as_long_as_it_says_the_same()
    {
        Assert.False(Knows(CheckCode.OtherLists, ["Preise", "Hinweise"], ["Preise", "Hinweise", "Neu"]));
        Assert.False(Knows(CheckCode.FieldsGone, ["Farbe"], ["Größe"]));
        Assert.True(Knows(CheckCode.FieldsGone, ["Farbe", "Größe"], ["Größe"]));
        Assert.True(Knows(CheckCode.DamagedCharacters, ["3"], ["16"]));
        Assert.False(Knows(CheckCode.DamagedCharacters, ["3"], ["17"]));
        Assert.True(Knows(CheckCode.ReplacedCharacters, ["≥≤"], ["≤"]));
        Assert.False(Knows(CheckCode.ReplacedCharacters, ["≥"], ["≥≤"]));

        static bool Knows(CheckCode code, string[] before, string[] now) => RunJudge.MayGo(RunOrder.Go("de"), [new(code, now)], [new(code, before)]);
    }

    [Fact]
    public void Nothing_to_compare_with_is_said_unless_it_is_the_first_time()
    {
        Assert.Equal([CheckCode.NothingToCompare], RunJudge.Of(Good with { IsAlone = true }).Select(reason => reason.Code));
        Assert.Equal([CheckCode.FirstTime], RunJudge.Of(Good with { IsAlone = true, IsFirst = true }).Select(reason => reason.Code));
    }
}
