using MatTransform.Core;
using MatTransform.Core.Backup;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Backup;

/// <summary>What becomes of what is here, and what is refused, without a database.</summary>
public sealed class RestorePlanTests
{
    private static readonly string[] Columns = ["Nr", "Name", "EK", "Menge"];

    static RestorePlanTests() => AllTexts.Load();

    /// <summary>The target is here and lacks one field that the backup has. Whatever needs that field cannot come alone.</summary>
    [Theory]
    [InlineData(RestoreArea.Words)]
    [InlineData(RestoreArea.Outputs)]
    [InlineData(RestoreArea.Rules)]
    [InlineData(RestoreArea.Profiles)]
    public void What_needs_a_field_that_is_not_here_says_so(RestoreArea area)
    {
        var rule = new BackupRule("r", "Billig", RuleStage.Result, new RuleContent(Row: new DropRepeated("price", Occurrence.First)), "shop");
        var file = Of(
            Target(["sku", "price"]) with { Words = new WordList([new WordRow("w", new WordEntry("EK", "price"))]), Outputs = [Output("o", "Webshop", "price")] }, [rule], [Profile("falkner", "Falkner", "price")]);
        var without = Of(Target(["sku"]), [], []);
        var error = Assert.Throws<RuleException>(() => Plan(file, without, area));
        Assert.Equal("Rule.RestoreNeeds.Targets", error.Key);

        Plan(file, without, area, RestoreArea.Targets, RestoreArea.Outputs); // together with it
        Plan(file, Of(Target(["sku", "price"]), [], []), area); // or when it is here
        Plan(file with { Targets = [file.Targets[0] with { Fields = Target(["sku"]).Fields }] }, without, area); // it was gone already when the backup was made
    }

    [Fact]
    public void The_name_of_a_supplier_whose_profile_somebody_is_making_is_taken()
    {
        var plan = RestorePlan.Of(Of(Target(["sku"]), [], [Profile("falkner", "Falkner", "sku")]), Nothing, RestorePlan.AllAreas, ["FALKNER"]);
        Assert.Equal("Falkner (2)", Assert.Single(plan.Profiles).After.Name);
    }

    [Fact]
    public void Values_that_a_rule_is_tried_with_stay_when_the_file_has_none()
    {
        var rule = new BackupRule("r", "Preise", RuleStage.Field, new RuleContent([new TidySpaces()]), TestValues: "12,50");
        var here = Of(Target(["sku"]), [rule], []);
        var plan = Plan(here with { Rules = [rule with { TestValues = null }] }, here);
        Assert.False(Assert.Single(plan.Rules).IsChanged);
        Assert.Equal("7", Assert.Single(Plan(here with { Rules = [rule with { TestValues = "7" }] }, here).Rules).After.TestValues);
    }

    /// <summary>A word names the supplier it was learned from, so it goes along with the name.</summary>
    [Fact]
    public void Learned_words_get_the_name_that_the_supplier_has_afterwards()
    {
        var file = Of(Target(["price"]) with { Words = Learned("EK", "Falkner") }, [], [Profile("falkner", "Falkner", "price")]);
        var here = Of(Target(["price"]) with { Words = Learned("EK", "Falkner neu") }, [], [Profile("falkner", "Falkner neu", "price")]);
        Assert.Equal("Falkner", Assert.Single(Plan(file, here).WordsOf("shop").Rows).LearnedFrom);
        Assert.Equal("Falkner", Assert.Single(Plan(file, here, RestoreArea.Profiles).WordsOf("shop").Rows).LearnedFrom); // also when only the profile comes
        Assert.Equal("Falkner neu", Assert.Single(Plan(file, here, RestoreArea.Words).WordsOf("shop").Rows).LearnedFrom); // here it is called that, and keeps it
        var unlearned = here with { Targets = [Target(["price"])] };
        Assert.Equal("Falkner neu", Assert.Single(Plan(file, unlearned, RestoreArea.Words).WordsOf("shop").Rows).LearnedFrom); // a word that is new here too

        static WordList Learned(string word, string from) => new([new WordRow("w", new WordEntry(word, "price"), from)]);
    }

    [Fact]
    public void An_output_that_belongs_to_another_target_here_is_refused()
    {
        var file = Of(Target(["sku"]) with { Outputs = [Output("o", "Webshop")] }, [], []);
        var here = new BackupContent(BackupKind.Backup, file.Created, [Target(["sku"]), Target(["sku"]) with { Key = "other", Name = "Kasse", Outputs = [Output("o", "Webshop")] }], [], []);
        var error = Assert.Throws<RuleException>(() => Plan(file, here));
        Assert.Equal(("Rule.RestoreOutput", "Webshop"), (error.Key, error.Values[0]));
    }

    [Fact]
    public void A_field_whose_name_another_field_here_has_is_refused()
    {
        var file = Of(Target(["sku", "price"]), [], []);
        var same = Target(["sku"]);
        foreach (var field in new[] { new TargetField("mine", "FIELD PRICE", "mine", FieldType.Text), new TargetField("mine", "Mine", "Price", FieldType.Text) })
        {
            var here = Of(same with { Fields = new FieldList([.. same.Fields.Rows, new FieldRow(field, FieldGroup.Article)]) }, [], []);
            Assert.Equal("Rule.RestoreField", Assert.Throws<RuleException>(() => Plan(file, here)).Key);
        }
    }

    [Fact]
    public void Outputs_stand_in_the_order_of_the_backup_again()
    {
        var file = Of(Target(["sku"]) with { Outputs = [Output("a", "A"), Output("b", "B")] }, [], []);
        var here = Of(Target(["sku"]) with { Outputs = [Output("b", "B"), Output("mine", "Mine"), Output("a", "A")] }, [], []);
        var plan = Plan(file, here);
        Assert.Equal(["a", "b", "mine"], Assert.Single(plan.Outputs).Rows.Select(row => row.After.Key)); // what is only here stays behind the same one
        var count = plan.Counts.Single(one => one.Area == RestoreArea.Outputs);
        Assert.Equal((0, 1, 1), (count.New, count.Changed, count.OnlyHere));
        Assert.Equal(["Webshop"], count.ChangedNames); // nothing else to name: it is the target whose files stand in another order
        Assert.Empty(Plan(here, here).Outputs);
    }

    [Fact]
    public void Everything_that_changes_has_a_name()
    {
        var file = Of(Target(["sku", "price"]) with { Words = new WordList([new WordRow("w", new WordEntry("EK", "price")), new WordRow("v", new WordEntry("Nr", "sku"))]), Outputs = [Output("o", "Shop neu"), Output("p", "Kasse")] },
            [new("r", "Preise", RuleStage.Field, new RuleContent([new TidySpaces()]))], [Profile("falkner", "Falkner", "price"), Profile("pellin", "Pellin", "sku")]);
        var here = Of(Target(["sku", "price"]) with { Name = "Alt", Words = new WordList([new WordRow("w", new WordEntry("EK", "sku"))]), Outputs = [Output("o", "Shop")] },
            [new("r", "Preise", RuleStage.Field, new RuleContent([new DigitsOnly()]))], [Profile("falkner", "Falkner", "sku")]);
        var counts = Plan(file, here).Counts.ToDictionary(one => one.Area);
        Assert.Equal(["Webshop"], counts[RestoreArea.Targets].ChangedNames);
        Assert.Equal((["Kasse"], ["Shop neu"]), (counts[RestoreArea.Outputs].NewNames.ToArray(), counts[RestoreArea.Outputs].ChangedNames.ToArray()), Pairs);
        Assert.Equal((["Nr"], ["EK"]), (counts[RestoreArea.Words].NewNames.ToArray(), counts[RestoreArea.Words].ChangedNames.ToArray()), Pairs);
        Assert.Equal(["Preise"], counts[RestoreArea.Rules].ChangedNames);
        Assert.Equal((["Pellin"], ["Falkner"]), (counts[RestoreArea.Profiles].NewNames.ToArray(), counts[RestoreArea.Profiles].ChangedNames.ToArray()), Pairs);
        Assert.All(counts.Values, one => Assert.Equal((one.New, one.Changed), (one.NewNames.Count, one.ChangedNames.Count)));

        static bool Pairs((string[], string[]) one, (string[], string[]) other) => one.Item1.SequenceEqual(other.Item1) && one.Item2.SequenceEqual(other.Item2);
    }

    /// <summary>Whatever is deleted cannot be restored, so a restore never makes the number smaller.</summary>
    [Theory]
    [InlineData(50, 10, null)]
    [InlineData(0, 10, null)]
    [InlineData(0, 100, null)]
    [InlineData(50, 50, null)]
    [InlineData(50, 100, 100)]
    [InlineData(50, 0, 0)]
    public void The_higher_number_of_deliveries_stays(int here, int file, int? then)
    {
        var plan = Plan(Nothing with { Settings = new BackupSettings(file) }, Nothing with { Settings = new BackupSettings(here) });
        Assert.Equal(then, plan.KeepDeliveries);
        Assert.Equal((then is null && here != file, then is not null), (plan.Keep!.IsLower, plan.Counts.Single(one => one.Area == RestoreArea.Settings).HasNews));
    }

    /// <summary>The same supplier from another installation has another key. Its lists fit both profiles afterwards, so somebody has to choose.</summary>
    [Fact]
    public void A_supplier_whose_lists_nobody_can_tell_apart_any_more_is_named()
    {
        var mine = Profile("mine", "Falkner GmbH", "sku") with { KnownColumns = Columns, FileStem = "falkner" };
        var here = Of(Target(["sku"]), [], [mine, Profile("other", "Pellin", "sku") with { KnownColumns = ["A", "B", "C", "D"] }]);
        var theirs = mine with { Key = "theirs", Name = "Falkner" };
        Assert.Equal(["Falkner GmbH"], Plan(Of(Target(["sku"]), [], [theirs]), here).Rivals);
        Assert.Empty(Plan(Of(Target(["sku"]), [], [theirs with { FileStem = "tannhof" }]), here).Rivals); // the name of the file still tells them apart
        Assert.Empty(Plan(Of(Target(["sku"]), [], [theirs with { KnownColumns = ["E", "F", "G", "H"] }]), here).Rivals);
        Assert.Empty(Plan(here, here).Rivals);
        Assert.Empty(Plan(Of(Target(["sku"]), [], [theirs]), here, RestoreArea.Targets).Rivals); // the profile does not come
    }

    private static BackupContent Nothing => new(BackupKind.Backup, new DateTime(2027, 1, 14, 2, 0, 0, DateTimeKind.Utc), [], [], []);

    private static RestorePlan Plan(BackupContent file, BackupContent here, params RestoreArea[] areas) => RestorePlan.Of(file, here, areas.Length == 0 ? RestorePlan.AllAreas : areas.ToHashSet(), []);

    private static BackupContent Of(BackupTarget target, IReadOnlyList<BackupRule> rules, IReadOnlyList<BackupProfile> profiles) => Nothing with { Targets = [target], Rules = rules, Profiles = profiles };

    private static BackupTarget Target(string[] fields) =>
        new("shop", "Webshop", "articles", new FieldList([.. fields.Select(field => new FieldRow(new TargetField(field, "Field " + field, field, FieldType.Text), FieldGroup.Article))]), new WordList([]), []);

    private static BackupOutput Output(string key, string name, params string[] fields) => new(key, name, new Output(name, new CsvFormat()) { Fields = fields });

    private static BackupProfile Profile(string key, string name, string field) =>
        new(key, name, [new BackupVersion(1, new ProfileContent(new Profile { Fields = [new FieldMapping(field, "EK")] }, "shop", []), VersionTitle.First, Nothing.Created)], []);
}
