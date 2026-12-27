using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Running;

namespace MatTransform.Web.Infrastructure;

/// <summary>The sentences for a question about columns.</summary>
public static class QuestionText
{
    /// <summary>In one line: "The column “EK net” is missing. Is it “Net price”?"</summary>
    public static string Short(IReadOnlyList<ColumnQuestion> questions)
    {
        ArgumentNullException.ThrowIfNull(questions);
        return questions switch
        {
            [{ Candidate: { } candidate } one] => PageTexts.Get("Question.Missing.Is", PageTexts.ColumnOf(one.Column), PageTexts.ColumnOf(candidate)),
            [var one] => PageTexts.Get("Question.Missing", PageTexts.ColumnOf(one.Column)),
            [] => PageTexts.Get("State.Question"),
            _ => PageTexts.Get("Question.Missing.Many", questions.Count),
        };
    }

    /// <summary>What the rules do that need the column.</summary>
    public static IEnumerable<string> Rules(ColumnQuestion asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        var terms = new RuleTerms(new Dictionary<string, RuleField>(), new Dictionary<string, string>(), PageTexts.ColumnOf);
        return asked.Rules.Select(rule => terms.Sentence(PageTexts.Language, Stage.Rows, rule));
    }

    /// <summary>What the page asks.</summary>
    public static string Heading(IReadOnlyList<ColumnQuestion> questions)
    {
        ArgumentNullException.ThrowIfNull(questions);
        return questions is [{ Candidate: { } candidate } one] ? PageTexts.Get("Question.Is", PageTexts.ColumnOf(candidate), one.Fields is [var field, ..] ? PageTexts.Get("Question.Field", field) : PageTexts.Get("Question.Name", PageTexts.ColumnOf(one.Column))) : PageTexts.Get("Question.Which");
    }
}
