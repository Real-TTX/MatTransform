using MatTransform.Core.Profiles;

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

    /// <summary>What the page asks.</summary>
    public static string Heading(IReadOnlyList<ColumnQuestion> questions)
    {
        ArgumentNullException.ThrowIfNull(questions);
        return questions is [{ Candidate: { } candidate } one] ? PageTexts.Get("Question.Is", PageTexts.ColumnOf(candidate), one.Fields is [var field, ..] ? PageTexts.Get("Question.Field", field) : PageTexts.Get("Question.Name", PageTexts.ColumnOf(one.Column))) : PageTexts.Get("Question.Which");
    }
}
