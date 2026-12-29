using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;

namespace MatTransform.Tests.Core.Profiles;

/// <summary>What is asked about a missing column, and what the answer changes.</summary>
public sealed class ColumnAnswerTests
{
    private static readonly FieldList Fields = new([
        new FieldRow(new TargetField("sku", "Artikelnummer", "sku", FieldType.Text) { Required = true }, FieldGroup.Article),
        new FieldRow(new TargetField("name", "Bezeichnung", "name", FieldType.Text), FieldGroup.Article),
        new FieldRow(new TargetField("price", "Preis netto", "price", FieldType.Money), FieldGroup.Prices)]);

    private static readonly Dictionary<string, RuleContent> Rules = new()
    {
        ["steps"] = new RuleContent([new TidySpaces(), new AppendColumn("Farbe", " ")], null),
        ["outer"] = new RuleContent([new SavedSteps("steps")], null),
        ["row"] = new RuleContent(null, new DropWhen(new Condition("Status", Comparison.Is, "alt"))),
    };

    private static readonly ProfileContent Content = new(new Profile
    {
        Fields = [new FieldMapping("sku", "Nummer"), new FieldMapping("name", "Text") { Steps = [new SavedSteps("outer"), new WhenEmptyColumn("Kurztext")] }, new FieldMapping("price", "EK netto")],
        RowRules = [new SavedRowRule("row"), new FillFromAbove("Text"), new DropRepeated("Nummer", Occurrence.First)],
    }, "shop", []);

    [Fact]
    public void A_new_name_goes_everywhere_the_old_one_stood()
    {
        var after = Apply(new("ek NETTO", AnswerKind.Always, "Netto-EK"), new("Text", AnswerKind.Once, "Titel"), new("Kurztext", AnswerKind.Once, "Kurz"), new("Nummer", AnswerKind.Once, "Nr"));
        Assert.Equal(["Nr", "Titel", "Netto-EK"], after.Fields.Select(field => field.Column));
        Assert.Equal([new SavedSteps("outer"), new WhenEmptyColumn("Kurz")], after.Fields[1].Steps);
        Assert.Equal([new SavedRowRule("row"), new FillFromAbove("Titel"), new DropRepeated("Nr", Occurrence.First)], after.RowRules);
    }

    /// <summary>Other suppliers use the same rule, and their columns are called as they were.</summary>
    [Fact]
    public void A_saved_rule_is_written_out_for_this_profile()
    {
        var after = Apply(new("Farbe", AnswerKind.Always, "Ton"), new("Status", AnswerKind.Always, "Zustand"));
        Assert.Equal([new TidySpaces(), new AppendColumn("Ton", " "), new WhenEmptyColumn("Kurztext")], after.Fields[1].Steps);
        Assert.Equal(new DropWhen(new Condition("Zustand", Comparison.Is, "alt")), after.RowRules[0]);
    }

    [Fact]
    public void Without_the_column_the_field_is_empty_and_the_rule_is_off_and_keeps_its_place()
    {
        var after = Apply(new("EK netto", AnswerKind.Empty), new("Status", AnswerKind.Empty), new("Kurztext", AnswerKind.Empty));
        Assert.Null(after.Fields[2].Column);
        Assert.Equal((3, true, false), (after.RowRules.Count, after.RowRules[0].Off, after.RowRules[1].Off));
        Assert.Equal([false, true], after.Fields[1].Steps.Select(step => step.Off));
    }

    /// <summary>Another row with the headings has other columns.</summary>
    [Fact]
    public void An_answer_does_not_count_when_the_list_is_read_another_way()
    {
        ColumnAnswer[] answers = [new(Content.Profile.Fields.First(field => field.Column is not null).Column!, AnswerKind.Once, "EK")];
        Assert.Equal(answers, ColumnAnswers.For(Content, Content with { AlwaysAsk = true }, answers, Rules));
        Assert.Empty(ColumnAnswers.For(Content, Content with { Profile = Content.Profile with { Reading = new ReadOptions { HeaderRow = 3 } } }, answers, Rules));
    }

    [Fact]
    public void Without_an_answer_nothing_changes() => Assert.Same(Content, ColumnAnswers.Apply(Content, [], Rules));

    [Fact]
    public void The_question_names_the_field_and_proposes_a_free_column()
    {
        var asked = Ask(["EK netto", "Text"], ["Nummer", "Netto-EK", "Text lang", "Kurztext", "Farbe", "Status"]);
        Assert.Equal(("EK netto", "Preis netto", true, false, "Netto-EK"), (asked[0].Column, asked[0].Fields.Single(), asked[0].CanStayEmpty, asked[0].IsForRules, asked[0].Candidate));
        Assert.Equal("1,20", asked[0].Before!.Samples[0].Text);
        Assert.Null(asked[1].Before);
    }

    [Fact]
    public void A_column_that_is_in_use_or_has_no_name_is_not_proposed()
    {
        Assert.Null(Ask(["EK netto"], ["Nummer", "Text", "Empty4"])[0].Candidate);
        var twice = new ProfileContent(new Profile { Fields = [new FieldMapping("sku", "EK netto"), new FieldMapping("price", "EK netto 1")] }, "shop", []);
        Assert.Single(ColumnQuestion.Of(twice, ["EK netto", "EK netto 1"], [new("Netto-EK", 1, [])], [], Fields, WordList.New, Rules), asked => asked.Candidate is not null);
    }

    [Fact]
    public void The_word_that_was_learned_for_a_field_comes_first()
    {
        var words = new WordList([new WordRow("w", new WordEntry("Kosten", "price")), .. WordList.New.Rows]);
        Assert.Equal("Kosten", ColumnQuestion.Of(Content, ["EK netto"], [new("EK netto alt", 1, []), new("Kosten", 1, [])], [], Fields, words, Rules)[0].Candidate);
    }

    [Fact]
    public void A_required_field_cannot_stay_empty_and_a_rule_can_be_left_out()
    {
        Assert.False(Ask(["Nummer"], ["Nr"])[0].CanStayEmpty);
        Assert.Equal((true, true), Ask(["Status"], ["Nr"]) is [var one] ? (one.CanStayEmpty, one.IsForRules) : default);
        Assert.Equal([Rules["row"].Row!], Ask(["Status"], ["Nr"])[0].Rules); // named by what it does, also when it is a saved one
        Assert.Equal((true, false, "Bezeichnung"), Ask(["Farbe"], ["Nr"]) is [var other] ? (other.CanStayEmpty, other.IsForRules, other.Fields.Single()) : default);
    }

    [Fact]
    public void Every_origin_of_a_version_has_its_words()
    {
        MatTransform.Tests.Support.AllTexts.Load();
        Assert.Equal("„Netto-EK“ statt „EK netto“", VersionTitle.Answered([new("EK netto", AnswerKind.Always, "Netto-EK")]).Text("de"));
        Assert.Equal("2 Spalten heißen anders", VersionTitle.Answered([new("a", AnswerKind.Always, "b"), new("c", AnswerKind.Always, "d")]).Text("de"));
        Assert.Equal("Kopie von Falkner", VersionTitle.CopyOf("Falkner").Text("de"));
        Assert.Equal("Fassung 5 zurückgeholt", VersionTitle.Back(5).Text("de"));
        Assert.Equal("Angelegt", VersionTitle.First.Text("de"));
        Assert.Equal("Kopie von Falkner", EngineJson.Read<VersionTitle>(EngineJson.Write(VersionTitle.CopyOf("Falkner"))).Text("de"));
    }

    private static Profile Apply(params ColumnAnswer[] answers) => ColumnAnswers.Apply(Content, answers, Rules).Profile;

    private static IReadOnlyList<ColumnQuestion> Ask(string[] missing, string[] now) =>
        ColumnQuestion.Of(Content, missing, [.. now.Select(name => new FoundColumn(name, 1, []))], [new FoundColumn("EK netto", 1, [new FoundSample("1,20")])], Fields, WordList.New, Rules);
}
