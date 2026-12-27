using System.Globalization;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Tests.Support;
using MatTransform.Web.Pages.Profiles;

namespace MatTransform.Tests.Pages;

/// <summary>Two versions side by side: whatever is different is named, and never with the same words on both sides.</summary>
public sealed class VersionTextTests
{
    private static readonly VersionWords Words = new(
        new FieldList([new FieldRow(new TargetField("name", "Bezeichnung", "name", FieldType.Text), FieldGroup.Article), new FieldRow(new TargetField("price", "Preis netto", "price", FieldType.Money), FieldGroup.Prices)]),
        new Dictionary<string, RuleName> { ["rows"] = new("Nur lieferbare", RuleStage.Rows), ["steps"] = new("Preis putzen", RuleStage.Field) }, new Dictionary<string, string> { ["shop"] = "Webshop", ["till"] = "Kasse" }, "Artikel");

    private static readonly DropWhen Old = new(new Condition("Status", Comparison.Is, "alt"));

    private static readonly ProfileContent Before = new(new Profile
    {
        Fields = [new FieldMapping("name", "Text") { Steps = [new RemoveText("x")] }, new FieldMapping("price", "EK")],
        SharedSteps = [new SharedStep("s1", new TidySpaces())],
        RowRules = [Old],
        ResultRules = [new DropRepeated("name", Occurrence.First)],
    }, "t", ["shop"]);

    public static TheoryData<string> Kinds => [.. Changes.Keys];

    private static Dictionary<string, Func<ProfileContent, ProfileContent>> Changes { get; } = new()
    {
        ["sheet"] = content => With(content, profile => profile with { Reading = new ReadOptions { List = "Preise" } }),
        ["no header"] = content => With(content, profile => profile with { Reading = new ReadOptions { HeaderRow = 0 } }),
        ["tab"] = content => With(content, profile => profile with { Reading = new ReadOptions { Delimiter = '\t' } }),
        ["numbers"] = content => With(content, profile => profile with { Numbers = Enum.GetValues<NumberStyle>()[^1] }),
        ["dates"] = content => With(content, profile => profile with { Dates = Enum.GetValues<DateStyle>()[^1] }),
        ["known sheets"] = content => content with { KnownLists = ["Preise", "Alt"] },
        ["column"] = content => Field(content, mapping => mapping with { Column = "Titel" }),
        ["no column"] = content => Field(content, mapping => new FieldMapping(mapping.FieldId)),
        ["step"] = content => Field(content, mapping => mapping with { Steps = [new RemoveText("y")] }),
        ["step off"] = content => Field(content, mapping => mapping with { Steps = [new RemoveText("x") { Off = true }] }),
        ["order"] = content => Field(content, mapping => mapping with { Steps = [new PutInFront("a"), new RemoveText("x")] }),
        ["saved steps"] = content => Field(content, mapping => mapping with { Steps = [new SavedSteps("steps")] }),
        ["without shared"] = content => Field(content, mapping => mapping with { WithoutShared = ["s1"] }),
        ["shared"] = content => With(content, profile => profile with { SharedSteps = [] }),
        ["for all"] = content => With(content, profile => profile with { SharedForAllFields = true }),
        ["rule value"] = content => With(content, profile => profile with { RowRules = [new DropWhen(new Condition("Status", Comparison.Is, "neu"))] }),
        ["rule off"] = content => With(content, profile => profile with { RowRules = [Old with { Off = true }] }),
        ["saved rule"] = content => With(content, profile => profile with { RowRules = [new SavedRowRule("rows")] }),
        ["no rule"] = content => With(content, profile => profile with { ResultRules = [] }),
        ["other article"] = content => With(content, profile => profile with { ResultRules = [new DropRepeated("name", Occurrence.Last)] }),
        ["outputs"] = content => content with { Outputs = ["shop", "till"] },
        ["next time"] = content => content with { AlwaysAsk = true },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Whatever_is_different_reads_differently(string kind)
    {
        AllTexts.Load();
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
        var after = Changes[kind](Before);
        var change = Assert.Single(VersionDiff.Between(Before, after));
        var (one, other) = (new VersionText(Before, Words).Of(change), new VersionText(after, Words).Of(change));
        Assert.NotEqual(one, other);
        Assert.All(new[] { one, other, VersionText.NameOf(change, Words) }, text => Assert.False(string.IsNullOrWhiteSpace(text)));
    }

    private static ProfileContent With(ProfileContent content, Func<Profile, Profile> change) => content with { Profile = change(content.Profile) };

    private static ProfileContent Field(ProfileContent content, Func<FieldMapping, FieldMapping> change) => With(content, profile => profile with { Fields = [change(profile.Fields[0]), profile.Fields[1]] });
}
