using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Profiles;

/// <summary>What a version says about itself.</summary>
public sealed class VersionDiffTests
{
    static VersionDiffTests() => AllTexts.Load();

    private static readonly FieldList Fields = new([new FieldRow(new TargetField("p", "Preis netto", "price", FieldType.Money), FieldGroup.Article)]) { Gone = [new GoneField("c", "Farbe")] };
    private static readonly ProfileContent Before = new(new Profile { Fields = [new FieldMapping("p") { Column = "EK" }] }, "target", ["a", "b"]);

    [Fact]
    public void Nothing_new_is_no_version()
    {
        Assert.Empty(VersionDiff.Between(Before, Before with { Outputs = ["b", "a"], Touched = ["p"] }));
        Assert.Empty(VersionDiff.Between(Before, With(new FieldMapping("p") { Column = "EK" }, new FieldMapping("c")))); // a field without anything says nothing
    }

    [Fact]
    public void One_change_is_named_and_several_are_counted()
    {
        Assert.Equal(("Preis netto geändert", "Preis netto changed"), Title(With(new FieldMapping("p") { Column = "EK", Steps = [new RoundTo(2)] })));
        Assert.Equal(("Farbe geändert", "Farbe changed"), Title(With(Before.Profile.Fields[0], new FieldMapping("c") { Column = "Farbe" })));
        Assert.Equal(("Ausgaben geändert", "Outputs changed"), Title(Before with { Outputs = ["a"] }));
        Assert.Equal(("Einlesen geändert", "Reading changed"), Title(Before with { Profile = Before.Profile with { Numbers = NumberStyle.English } }));
        Assert.Equal(("Einlesen geändert", "Reading changed"), Title(Before with { KnownLists = ["Preise", "Hinweise"] })); // what somebody has decided about the sheets is kept
        Assert.Equal(("2 Änderungen", "2 changes"), Title(Before with { Profile = Before.Profile with { Numbers = NumberStyle.English }, Outputs = [] }));
        Assert.Equal("Angelegt", VersionTitle.First.Text("de"));
    }

    private static ProfileContent With(params FieldMapping[] fields) => Before with { Profile = Before.Profile with { Fields = fields } };

    private static (string German, string English) Title(ProfileContent after)
    {
        var title = VersionTitle.Of(VersionDiff.Between(Before, after), Fields);
        return (title.Text("de"), title.Text("en"));
    }
}
