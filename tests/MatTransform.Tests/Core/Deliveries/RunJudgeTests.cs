using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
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
        Assert.Equal([CheckCode.ColumnsMissing, CheckCode.RulesMissing, CheckCode.NoOutput, CheckCode.OutputBroken, CheckCode.FieldsGone, CheckCode.DamagedCharacters, CheckCode.FirstTime, CheckCode.AlwaysAsk], reasons.Select(reason => reason.Code));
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
                CheckCode.FieldMissing or CheckCode.PriceHigher or CheckCode.PriceLower or CheckCode.PriceTimes or CheckCode.PricesUneven or CheckCode.PricesApart or CheckCode.NewcomersApart or CheckCode.ValuesChanged
                    or CheckCode.AverageHigher or CheckCode.AverageLower => new(code, "Preis netto", "12", "3"),
                CheckCode.GroupHigher or CheckCode.GroupLower or CheckCode.FieldFilled => new(code, "Preis netto", "12", "30", "3"),
                CheckCode.OneValue => new(code, "Bestand", "12", "0", "WholeNumber"),
                CheckCode.BrokenLetters => new(code, "Bezeichnung", "12", "K?bel"),
                CheckCode.OlderDate => new(code, "Gültig ab", "2027-01-01", "2027-02-01"),
                CheckCode.FarDate => new(code, "Gültig ab", "2072-02-01"),
                CheckCode.FromBackup => new(code, nameof(BackupKind.Backup)),
                CheckCode.CameTogether => CheckReason.Together("april.csv", 7),
                CheckCode.UnitChanged => new(code, "Preis netto", "1", "30", "eur", "eur/100stk"),
                CheckCode.UnitNew or CheckCode.UnitGone => new(code, "Preis netto", "eur"),
                CheckCode.Repeated => new(code, "1", "2", "0"),
                CheckCode.EarlierFile or CheckCode.EarlierPrices => CheckReason.Earlier(code, new DateOnly(2027, 1, 3), 7, new DateOnly(2027, 2, 3)),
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
    public void The_gravest_reason_comes_first_and_the_way_last()
    {
        Assert.All(Enum.GetValues<CheckCode>().Select(code => new CheckReason(code)), reason => Assert.Equal(reason.Blocks, reason.Rank < 0));
        var reasons = RunJudge.Of(Good with { AlwaysAsk = true, DamagedCharacters = 2, Odd = [new(CheckCode.ChangedSince), new(CheckCode.FewerRows, "1", "2"), new(CheckCode.PriceTimes, "Preis", "100"), new(CheckCode.OtherArticles, "1", "50", "Falkner")] });
        Assert.Equal([CheckCode.OtherArticles, CheckCode.PriceTimes, CheckCode.FewerRows, CheckCode.DamagedCharacters, CheckCode.ChangedSince, CheckCode.AlwaysAsk], reasons.Select(reason => reason.Code));
    }

    /// <summary>Whoever reads five knows enough. What is only a hint is never left out, because it may be the only one that is said.</summary>
    [Fact]
    public void Five_differences_are_shown_and_the_gravest_of_them()
    {
        CheckCode[] odd = [CheckCode.NewReport, CheckCode.FewerRows, CheckCode.Repeated, CheckCode.EarlierFile, CheckCode.MoreHeldBack, CheckCode.NothingToTell, CheckCode.OtherArticles];
        Assert.Equal([CheckCode.OtherArticles, CheckCode.EarlierFile, CheckCode.Repeated, CheckCode.FewerRows, CheckCode.MoreHeldBack, CheckCode.DamagedCharacters],
            RunJudge.Of(Good with { DamagedCharacters = 2, Odd = [.. odd.Select(code => new CheckReason(code, "1", "2", "3"))] }).Select(reason => reason.Code));
    }

    [Fact]
    public void A_file_that_went_out_before_is_named_by_its_day()
    {
        var reason = CheckReason.Earlier(CheckCode.EarlierFile, new DateOnly(2027, 1, 3), 7, new DateOnly(2027, 2, 3));
        Assert.Equal(("Diese Datei ging schon am 3. Januar raus.", "This file already went out on 3 January.", 7), (reason.Text("de"), reason.Text("en"), reason.Delivery));
        Assert.Equal("Diese Datei ging schon am 3. Dezember 2026 raus.", CheckReason.Earlier(CheckCode.EarlierFile, new DateOnly(2026, 12, 3), 7, new DateOnly(2027, 2, 3)).Text("de"));
    }

    /// <summary>The sheet is called after the month, and beside it are always the terms of delivery.</summary>
    [Fact]
    public void The_same_other_sheets_are_known_whatever_the_first_one_is_called()
    {
        CheckReason january = new(CheckCode.OtherLists, "Januar", "AGB");
        Assert.True(new CheckReason(CheckCode.OtherLists, "Februar", "AGB").IsKnownFrom([january]));
        Assert.False(new CheckReason(CheckCode.OtherLists, "Februar", "AGB", "Neuheiten").IsKnownFrom([january]));
        Assert.False(new CheckReason(CheckCode.OtherLists, "AGB", "Januar").IsKnownFrom([january]));
    }

    [Fact]
    public void A_list_from_before_the_update_is_not_called_missing()
    {
        Assert.Equal("Zu diesem Profil gibt es keine ausgegebene Lieferung mehr zum Vergleichen.", Assert.Single(RunJudge.Of(Good with { IsAlone = true })).Text("de"));
        Assert.Equal("Die letzte Liste ging vor dem Update raus. Ab jetzt wird verglichen.", Assert.Single(RunJudge.Of(Good with { IsAlone = true, IsBeforeUpdate = true })).Text("de"));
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
