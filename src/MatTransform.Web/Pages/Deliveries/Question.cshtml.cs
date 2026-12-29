using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>What somebody has chosen for one column.</summary>
public sealed record AnswerInput
{
    /// <summary>The column that is missing.</summary>
    public string Column { get; init; } = "";

    /// <summary>The one that was proposed when the page was drawn. The question may propose another one by now.</summary>
    public string? Candidate { get; init; }

    public AnswerChoice? Choice { get; init; }

    /// <summary>The column that somebody has looked up.</summary>
    public string? Other { get; init; }

    /// <summary>That one from now on.</summary>
    public bool Forever { get; init; }

    /// <returns>Nothing when no answer was chosen.</returns>
    public TypedAnswer? Read() => Choice switch
    {
        AnswerChoice.Always => new TypedAnswer(Column, AnswerKind.Always, Candidate),
        AnswerChoice.Once => new TypedAnswer(Column, AnswerKind.Once, Candidate),
        AnswerChoice.Other => new TypedAnswer(Column, Forever ? AnswerKind.Always : AnswerKind.Once, Other),
        AnswerChoice.Empty => new TypedAnswer(Column, AnswerKind.Empty, null),
        _ => string.IsNullOrEmpty(Other) ? null : new TypedAnswer(Column, Forever ? AnswerKind.Always : AnswerKind.Once, Other), // the columns are there to choose from without a choice before them
    };

    /// <summary>What is chosen when the page opens: what was answered before, or else the column that was found.</summary>
    /// <param name="mayTeach">The person may change profiles.</param>
    public static AnswerInput Of(ColumnQuestion asked, ColumnAnswer? given, bool mayTeach)
    {
        ArgumentNullException.ThrowIfNull(asked);
        var input = new AnswerInput { Column = asked.Column, Candidate = asked.Candidate };
        return given switch
        {
            null => input with { Choice = asked.Candidate is null ? null : mayTeach ? AnswerChoice.Always : AnswerChoice.Once },
            { Kind: AnswerKind.Empty } => input with { Choice = AnswerChoice.Empty },
            _ when given.NewColumn == asked.Candidate => input with { Choice = given.Kind == AnswerKind.Always && mayTeach ? AnswerChoice.Always : AnswerChoice.Once },
            _ => input with { Choice = AnswerChoice.Other, Other = given.NewColumn, Forever = given.Kind == AnswerKind.Always && mayTeach },
        };
    }
}

public enum AnswerChoice
{
    Always,
    Once,
    Other,
    Empty,
}

/// <summary>One question on the page.</summary>
/// <param name="Place">Its number in the form.</param>
public sealed record AskedColumn(int Place, ColumnQuestion Asked, AnswerInput Input, string? Error);

/// <summary>A column is missing: which one is it now?</summary>
[Needs(Right.Deliver)]
public sealed class QuestionModel(QuestionService questions) : PersonPage
{
    private const int LongestSample = 30;

    [BindProperty]
    public List<AnswerInput> Answers { get; set; } = [];

    public long Delivery { get; private set; }

    public OpenQuestion Question { get; private set; } = null!;

    public bool MayTeach => Person.Can(Right.EditProfiles);

    public IEnumerable<AskedColumn> Asked => Question.Columns.Select((asked, place) => new AskedColumn(place, asked, Answers.Find(answer => answer.Column == asked.Column) ?? AnswerInput.Of(asked, null, MayTeach), ModelState[$"{nameof(Answers)}[{place}]"]?.Errors.FirstOrDefault()?.ErrorMessage));

    /// <summary>All columns of the file, each with a value to know it by.</summary>
    public IEnumerable<Choice> Offers => Question.Offers.Select(offer => new Choice(offer.Name, offer.Samples.Count == 0 ? PageTexts.ColumnOf(offer.Name) : T("Question.Other.Sample", PageTexts.ColumnOf(offer.Name), CleanText.Cut(EngineText.Of(PageTexts.Language, offer.Samples[0]), LongestSample))));

    public async Task<IActionResult> OnGetAsync(long id)
    {
        if (!await LoadAsync(id))
        {
            return Redirect($"/deliveries/{id}");
        }

        Begin();
        return Page();
    }

    /// <param name="version">The version of the profile that has asked.</param>
    public async Task<IActionResult> OnPostAsync(long id, int version)
    {
        if (await TryAsync(() => questions.AnswerAsync(Person, id, version, [.. Answers.Select(answer => answer.Read()).OfType<TypedAnswer>()], Ct)) || !await LoadAsync(id))
        {
            return Redirect($"/deliveries/{id}");
        }

        if (Overtaken)
        {
            Begin(); // it may be another question
        }

        return Page();
    }

    private void Begin() => Answers = [.. Question.Columns.Select(asked => AnswerInput.Of(asked, Question.Given.FirstOrDefault(given => given.Column == asked.Column), MayTeach))];

    /// <returns>False when there is nothing to answer any more.</returns>
    private async Task<bool> LoadAsync(long id)
    {
        Delivery = id;
        if (await questions.GetAsync(Person, id, Ct) is not { } question)
        {
            return false;
        }

        Question = question;
        return true;
    }
}
