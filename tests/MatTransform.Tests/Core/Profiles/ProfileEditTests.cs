using MatTransform.Core;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Tests.Core.Profiles;

/// <summary>The changes somebody can make to a profile.</summary>
public sealed class ProfileEditTests
{
    private static readonly ProfileContent Empty = new(new Profile(), "articles", ["csv"]);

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

        content = ProfileEdit.ChangeStep(content, field, 1, new RemoveText("$"));
        content = ProfileEdit.SwitchStep(content, field, 1);
        Assert.Equal([new ChangeCase(LetterCase.Upper), new RemoveText("$") { Off = true }], ProfileEdit.StepsOf(content, field));
        Assert.True(ProfileEdit.StepsOf(ProfileEdit.ChangeStep(content, field, 1, new RemoveText("!")), field)[1].Off); // a change does not switch it on

        content = ProfileEdit.SortSteps(content, field, [1, 0]);
        Assert.IsType<RemoveText>(ProfileEdit.StepsOf(content, field)[0]);
        content = ProfileEdit.RemoveStep(content, field, 0);
        Assert.IsType<ChangeCase>(Assert.Single(ProfileEdit.StepsOf(content, field)));
    }

    [Fact]
    public void A_place_that_does_not_exist_is_refused()
    {
        Assert.Throws<NotFoundException>(() => ProfileEdit.RemoveStep(Empty, "price", 0));
        Assert.Throws<NotFoundException>(() => ProfileEdit.SwitchStep(Empty, ProfileEdit.All, -1));
        Assert.Throws<NotFoundException>(() => ProfileEdit.SwitchHere(Empty, "price", "nobody"));
        var one = ProfileEdit.AddStep(Empty, "price", new FirstNumber(), out _);
        Assert.Throws<ConflictException>(() => ProfileEdit.SortSteps(one, "price", [0, 0]));
    }

    [Fact]
    public void A_shared_step_is_switched_off_for_one_field_and_forgotten_there_when_it_goes()
    {
        var content = ProfileEdit.AddStep(ProfileEdit.SetColumn(Empty, "name", "Bezeichnung", []), ProfileEdit.All, new TidySpaces(), out _);
        var id = content.Profile.SharedSteps[0].Id;
        content = ProfileEdit.SwitchHere(content, "name", id);
        Assert.Equal([id], ProfileEdit.Of(content, "name").WithoutShared);
        Assert.Empty(ProfileEdit.Of(ProfileEdit.SwitchHere(content, "name", id), "name").WithoutShared);
        Assert.Empty(ProfileEdit.Of(ProfileEdit.RemoveStep(content, ProfileEdit.All, 0), "name").WithoutShared);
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
    public void The_supplier_is_proposed_after_the_file(string file, string supplier) => Assert.Equal(supplier, SupplierName.Of(file));
}
