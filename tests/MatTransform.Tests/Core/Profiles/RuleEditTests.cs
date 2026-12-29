using MatTransform.Core;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Profiles;

/// <summary>The lists of rules for whole rows, and steps that become a rule.</summary>
public sealed class RuleEditTests
{
    private static readonly DropWhen NoPrice = new(new Condition("EK", Comparison.IsEmpty));
    private static readonly DropRepeated Twice = new("Nr", Occurrence.Last);
    private static readonly KeepWhen Keep = new(new Condition("Status", Comparison.Is, "aktiv"));
    private static readonly FillFromAbove Fill = new("Gruppe");

    static RuleEditTests() => AllTexts.Load();

    [Fact]
    public void Cells_are_filled_first_and_rows_are_left_out_before_duplicates()
    {
        var report = new ReportWhen(new Condition("EK", Comparison.IsEmpty));
        var content = Add(Add(Add(Empty, Twice, 0), NoPrice, 0), Fill, 0);
        Assert.Equal([Fill, NoPrice, Twice], content.Profile.RowRules);
        content = Add(Add(Add(content, Twice, 3), Keep, 2), report, 5);
        Assert.Equal([Fill, NoPrice, Keep, Twice, Twice, report], content.Profile.RowRules);
        Assert.Equal([Twice, Keep], RuleEdit.Sort(Add(Add(Empty, Twice, 0), Keep, 0), RuleStage.Rows, [StepKeys.Of([Twice])[0], StepKeys.Of([Keep])[0]]).Profile.RowRules); // who moves it there by hand knows why
        Assert.Empty(content.Profile.ResultRules);
        Assert.Equal([Twice], RuleEdit.Add(Empty, RuleStage.Result, Twice, out _).Profile.ResultRules);

        // the same when one of them is a saved rule
        var saved = new Dictionary<string, RowRule> { ["twice"] = Twice, ["keep"] = Keep };
        content = RuleEdit.Add(RuleEdit.Add(Empty, RuleStage.Rows, new SavedRowRule("twice"), out _, Meant), RuleStage.Rows, new SavedRowRule("keep"), out var first, Meant);
        Assert.Equal((0, new SavedRowRule("keep")), (first, content.Profile.RowRules[0]));

        RowRule? Meant(RowRule rule) => rule is SavedRowRule one ? saved[one.Name] : rule;

        static ProfileContent Add(ProfileContent content, RowRule rule, int place)
        {
            var after = RuleEdit.Add(content, RuleStage.Rows, rule, out var at);
            Assert.Equal(place, at);
            return after;
        }
    }

    [Fact]
    public void A_rule_is_found_by_what_it_is_and_not_by_its_place()
    {
        var content = Empty with { Profile = Empty.Profile with { RowRules = [Fill, NoPrice, Twice] } };
        var keys = StepKeys.Of(content.Profile.RowRules);
        var sorted = RuleEdit.Sort(content, RuleStage.Rows, [keys[2], keys[0], keys[1]]);
        Assert.Equal([Twice, Fill, NoPrice], sorted.Profile.RowRules);
        Assert.Equal([Twice, Fill], RuleEdit.Remove(sorted, RuleStage.Rows, keys[1]).Profile.RowRules);
        Assert.Equal([Twice, Fill, NoPrice with { Off = true }], RuleEdit.Switch(sorted, RuleStage.Rows, keys[1]).Profile.RowRules);
        var off = RuleEdit.Switch(content, RuleStage.Rows, keys[1]);
        Assert.Equal(NoPrice with { Condition = new Condition("Netto", Comparison.IsEmpty), Off = true }, RuleEdit.Change(off, RuleStage.Rows, StepKeys.Of(off.Profile.RowRules)[1], new DropWhen(new Condition("Netto", Comparison.IsEmpty)), out _).Profile.RowRules[1]); // a rule that is off stays off
        Assert.Throws<ConflictException>(() => RuleEdit.Remove(off, RuleStage.Rows, "gone"));
        Assert.Throws<ConflictException>(() => RuleEdit.Sort(content, RuleStage.Rows, [keys[0], keys[1]]));
        Assert.Throws<NotFoundException>(() => RuleEdit.Add(content, RuleStage.Field, NoPrice, out _));
    }

    [Fact]
    public void Steps_that_are_kept_leave_one_step_in_their_place()
    {
        var content = Empty with { Profile = Empty.Profile with { Fields = [new FieldMapping("p") { Column = "EK", Steps = [new FirstNumber(), new RoundTo(2)] }, new FieldMapping("c") { Column = "Farbe" }] } };
        var kept = ProfileEdit.Keep(content, "p", "key");
        Assert.Equal([new SavedSteps("key")], ProfileEdit.StepsOf(kept, "p"));
        Assert.Equal("EK", ProfileEdit.ColumnOf(kept.Profile, "p"));
        Assert.Equal("Farbe", ProfileEdit.ColumnOf(kept.Profile, "c"));
    }

    [Fact]
    public void Another_target_gets_the_rules_whose_fields_it_has()
    {
        TargetField[] from = [new("a", "Nummer", "sku", FieldType.Text), new("b", "Preis", "price", FieldType.Money), new("c", "Farbe", "colour", FieldType.Text)];
        TargetField[] to = [new("x", "Artikel", "SKU", FieldType.Text), new("y", "Netto", "price", FieldType.Money)];
        Assert.Equal([new DropRepeated("x", Occurrence.Last), new DropWhen(new Condition("y", Comparison.IsLess, "1"))],
            RuleEdit.Carry([new DropRepeated("a", Occurrence.Last), new DropWhen(new Condition("c", Comparison.IsEmpty)), new DropWhen(new Condition("b", Comparison.IsLess, "1")), new SavedRowRule("key")], from, to));
    }

    [Fact]
    public void A_version_says_that_the_rules_have_changed()
    {
        var fields = new FieldList([]);
        Assert.Equal("Regeln für Zeilen geändert", Title(RuleEdit.Add(Empty, RuleStage.Rows, NoPrice, out _)));
        Assert.Equal("Regeln für das Ergebnis geändert", Title(RuleEdit.Add(Empty, RuleStage.Result, Twice, out _)));

        string Title(ProfileContent after) => VersionTitle.Of(VersionDiff.Between(Empty, after), fields).Text("de");
    }

    private static ProfileContent Empty => new(new Profile(), "target", ["a"]);
}
