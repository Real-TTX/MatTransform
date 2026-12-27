using MatTransform.Core;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Tests.Core.Profiles;

/// <summary>The changes somebody can make to a profile.</summary>
public sealed class ProfileEditTests
{
    private static readonly ProfileContent Empty = new(new Profile(), "articles", ["csv"]);

    private static string Key(ProfileContent content, string field, int place) => StepKeys.Of(ProfileEdit.StepsOf(content, field))[place];

    [Fact]
    public void A_field_gets_a_column_and_loses_it_again()
    {
        var with = ProfileEdit.SetColumn(Empty, "price", "Preis", [new FirstNumber()]);
        var mapping = Assert.Single(with.Profile.Fields);
        Assert.Equal(("price", "Preis"), (mapping.FieldId, mapping.Column));
        Assert.IsType<FirstNumber>(Assert.Single(mapping.Steps));

        var own = ProfileEdit.AddStep(with, "price", new RoundTo(2), out _);
        var moved = ProfileEdit.SetColumn(own, "price", "Netto", []);
        Assert.Equal(["FirstNumber", "RoundTo"], ProfileEdit.StepsOf(moved, "price").Select(step => step.GetType().Name)); // what somebody has made stays

        Assert.Null(ProfileEdit.ColumnOf(ProfileEdit.SetColumn(own, "price", null, []).Profile, "price"));
        Assert.Empty(Empty.Profile.Fields);
    }

    [Theory]
    [InlineData("price")]
    [InlineData(ProfileEdit.All)]
    public void Steps_are_added_changed_switched_sorted_and_removed(string field)
    {
        var content = ProfileEdit.AddStep(Empty, field, new ChangeCase(LetterCase.Upper), out var first);
        content = ProfileEdit.AddStep(content, field, new RemoveText("€"), out var second);
        Assert.Equal((0, 1), (first, second));

        content = ProfileEdit.ChangeStep(content, field, Key(content, field, 1), new RemoveText("$"), out var changed);
        Assert.Equal(1, changed);
        content = ProfileEdit.SwitchStep(content, field, Key(content, field, 1));
        Assert.Equal([new ChangeCase(LetterCase.Upper), new RemoveText("$") { Off = true }], ProfileEdit.StepsOf(content, field));
        Assert.True(ProfileEdit.StepsOf(ProfileEdit.ChangeStep(content, field, Key(content, field, 1), new RemoveText("!"), out _), field)[1].Off); // a change does not switch it on

        content = ProfileEdit.SortSteps(content, field, [Key(content, field, 1), Key(content, field, 0)]);
        Assert.IsType<RemoveText>(ProfileEdit.StepsOf(content, field)[0]);
        content = ProfileEdit.RemoveStep(content, field, Key(content, field, 0));
        Assert.IsType<ChangeCase>(Assert.Single(ProfileEdit.StepsOf(content, field)));
    }

    [Fact]
    public void A_step_that_is_gone_is_refused()
    {
        Assert.Throws<ConflictException>(() => ProfileEdit.RemoveStep(Empty, "price", "nobody"));
        Assert.Throws<ConflictException>(() => ProfileEdit.SwitchStep(Empty, ProfileEdit.All, null));
        Assert.Throws<NotFoundException>(() => ProfileEdit.SwitchHere(Empty, "price", "nobody"));
        var one = ProfileEdit.AddStep(Empty, "price", new FirstNumber(), out _);
        Assert.Throws<ConflictException>(() => ProfileEdit.SortSteps(one, "price", []));
    }

    [Fact]
    public void A_shared_step_is_switched_off_for_one_field_and_forgotten_there_when_it_goes()
    {
        var content = ProfileEdit.AddStep(ProfileEdit.SetColumn(Empty, "name", "Bezeichnung", []), ProfileEdit.All, new TidySpaces(), out _);
        var id = content.Profile.SharedSteps[0].Id;
        content = ProfileEdit.SwitchHere(content, "name", id);
        Assert.Equal([id], ProfileEdit.Of(content, "name").WithoutShared);
        Assert.Empty(ProfileEdit.Of(ProfileEdit.SwitchHere(content, "name", id), "name").WithoutShared);
        Assert.Empty(ProfileEdit.Of(ProfileEdit.RemoveStep(content, ProfileEdit.All, Key(content, ProfileEdit.All, 0)), "name").WithoutShared);
    }

    [Fact]
    public void Other_columns_bring_a_new_proposal_only_where_nobody_has_decided()
    {
        var content = Empty with { Profile = new Profile { Fields = [new("sku", "Nr"), new("name", "Text"), new("brand", null) { Steps = [new FixedValue("Falkner")] }] } };
        content = ProfileEdit.SetColumn(ProfileEdit.SetColumn(content, "price", "Preis", []), "note", null, []);
        FieldMapping[] proposed = [new("sku", "Artikel"), new("name", "Name"), new("brand", "Marke"), new("price", "Netto"), new("note", "Notiz"), new("ean", "EAN")];

        var after = ProfileEdit.Propose(content, ["Artikel", "Text", "Name", "Marke", "Netto", "Notiz", "EAN"], proposed).Profile;
        Assert.Equal("Artikel", ProfileEdit.ColumnOf(after, "sku")); // its column is gone
        Assert.Equal("Text", ProfileEdit.ColumnOf(after, "name")); // is still there
        Assert.IsType<FixedValue>(Assert.Single(after.Fields, field => field.FieldId == "brand").Steps[0]);
        Assert.Equal("Preis", ProfileEdit.ColumnOf(after, "price")); // chosen by a person, and the workbench says that it is missing
        Assert.Null(ProfileEdit.ColumnOf(after, "note")); // emptied by a person
        Assert.Equal("EAN", ProfileEdit.ColumnOf(after, "ean"));
    }

    [Fact]
    public void Another_name_reaches_every_field_that_holds_the_old_one()
    {
        var content = Empty with { Profile = new Profile { Fields = [new("supplier", null) { Steps = [new FixedValue("Pellin")] }] } };
        Assert.Equal([new FixedValue("Tannhof")], ProfileEdit.StepsOf(ProfileEdit.Rename(content, "Pellin", "Tannhof"), "supplier"));
        var own = ProfileEdit.AddStep(content, "supplier", new FixedValue("Pellin"), out _);
        Assert.Equal([new FixedValue("Tannhof")], ProfileEdit.StepsOf(ProfileEdit.Rename(own, "Pellin", "Tannhof"), "supplier"));
        Assert.Equal([new FixedValue("Pellin")], ProfileEdit.StepsOf(ProfileEdit.Rename(content, "Falkner", "Tannhof"), "supplier")); // that is something else
    }

    [Fact]
    public void Another_target_takes_along_what_has_the_same_technical_name()
    {
        TargetField[] from = [new("a", "Nummer", "sku", FieldType.Text), new("b", "Preis", "price", FieldType.Money)];
        TargetField[] to = [new("x", "SKU", "SKU", FieldType.Text), new("y", "Marke", "brand", FieldType.Text)];
        var content = ProfileEdit.SetColumn(ProfileEdit.SetColumn(Empty, "a", "Artikel-Nr.", []), "b", "Preis", []);
        var moved = ProfileEdit.Move(content, from, "other", to, ["json"], [new FieldMapping("y", "Hersteller"), new FieldMapping("x", "EAN")]);
        Assert.Equal(("other", "json"), (moved.Target, Assert.Single(moved.Outputs)));
        Assert.Equal([("x", "Artikel-Nr."), ("y", "Hersteller")], moved.Profile.Fields.Select(field => (field.FieldId, field.Column!)));
    }

    [Fact]
    public void There_is_a_limit_for_the_steps()
    {
        var full = Empty with { Profile = new Profile { Fields = [.. Enumerable.Range(0, 301).Select(i => new FieldMapping("f" + i, "A") { Steps = [new TidySpaces()] })] } };
        Assert.Equal("Rule.TooManySteps", Assert.Throws<RuleException>(() => ProfileCheck.Normalise(full)).Key);
    }

    [Fact]
    public void What_a_profile_names_and_is_gone_is_found()
    {
        var content = new ProfileContent(new Profile { Fields = [new FieldMapping("a", "A") { Steps = [new SavedSteps("tidy"), new SavedSteps("lost")] }, new FieldMapping("old", "B")] }, "articles", ["csv", "gone"]);
        var gone = ProfileCheck.Gone(content, [new TargetField("a", "A", "a", FieldType.Text)], ["tidy"], ["csv"]);
        Assert.Equal(["lost"], gone.Rules);
        Assert.Equal(["old"], gone.Fields);
        Assert.Equal(["gone"], gone.Outputs);
        Assert.Equal(["tidy", "lost"], ProfileCheck.RulesOf(content.Profile));
    }

    [Fact]
    public void A_profile_comes_back_from_the_database_as_it_was()
    {
        var content = new ProfileContent(new Profile
        {
            Reading = new ReadOptions { Kind = FileKind.Delimited, HeaderRow = 3, Delimiter = '\t', Encoding = TextEncoding.Windows1252 },
            Numbers = NumberStyle.English,
            Fields = [new FieldMapping("a", "A") { Steps = [new AppendColumn("B", ", "), new WhenEmptyColumn("C"), new FixedValue("1,5"), new SavedSteps("tidy") { Off = true }], WithoutShared = ["s"] }],
        }, "articles", ["csv"]);
        var stored = EngineJson.Write(content);
        Assert.Equal(stored, EngineJson.Write(EngineJson.Read<ProfileContent>(stored)));
        Assert.Equal(content.Profile.Fields[0].Steps, EngineJson.Read<ProfileContent>(stored).Profile.Fields[0].Steps);
    }

    [Theory]
    [InlineData("lindvogel_preisliste_2027-01.csv", "Lindvogel")]
    [InlineData("Falkner Preise 2027.xlsx", "Falkner")]
    [InlineData("TANNHOF.xlsx", "TANNHOF")]
    [InlineData("pellin export.txt", "Pellin")]
    [InlineData("Artikelliste Tannhof 2027.csv", "Tannhof")]
    [InlineData("Preisliste.csv", "")]
    [InlineData("2027-01.csv", "")]
    [InlineData("tannhof_januar.csv", "Tannhof")]
    [InlineData("Tannhof Januar 2027.xlsx", "Tannhof")]
    [InlineData("januar_tannhof.csv", "Tannhof")]
    [InlineData("2027-01 Tannhof Preise.csv", "Tannhof")]
    [InlineData("tannhof_märz.csv", "Tannhof")]
    [InlineData("Lindvogel Dec 2026.csv", "Lindvogel")]
    [InlineData("may_tannhof.csv", "May Tannhof")]
    [InlineData("August Falkner.csv", "August Falkner")]
    [InlineData("falkner_farben_mai.csv", "Falkner Farben")]
    [InlineData("pellin2027.csv", "Pellin")]
    public void The_supplier_is_proposed_after_the_file(string file, string supplier) => Assert.Equal(supplier, SupplierName.Of(file));
}
