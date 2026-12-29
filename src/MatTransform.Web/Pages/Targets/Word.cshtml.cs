using System.ComponentModel.DataAnnotations;
using MatTransform.Core.Documents;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>One word of the dictionary. "new" in the address stands for one that is not there yet.</summary>
[Needs(Right.EditProfiles)]
public sealed class WordModel(TargetService targets) : TargetPage(targets)
{
    private const string New = "new";

    [BindProperty]
    public WordInput Input { get; set; } = new(null, null);

    /// <summary>What the form was filled in with; empty for something new.</summary>
    [BindProperty]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string Seen { get; set; } = "";

    /// <summary>The word as it is stored; nothing for a new one.</summary>
    public WordRow? Row { get; private set; }

    /// <summary>There is another word behind it.</summary>
    public bool HasNext { get; private set; }

    public string Form => $"{Here}/words/{Row?.Key ?? New}";

    public async Task OnGetAsync(long id, string word)
    {
        await FindAsync(id, word);
        Fill();
    }

    public Task<IActionResult> OnPostSaveAsync(long id, string word) => SaveAsync(id, word, goOn: false);

    public Task<IActionResult> OnPostSaveNextAsync(long id, string word) => SaveAsync(id, word, goOn: true);

    public async Task<IActionResult> OnPostDeleteAsync(long id, string word)
    {
        if (await TryAsync(() => Targets.DeleteWordAsync(Person, id, word, Seen, Ct), keepTyped: true))
        {
            Flash(T("Words.Deleted"));
            return Redirect($"/targets/{id}/words");
        }

        return await ShowAsync(id, word);
    }

    private async Task<IActionResult> SaveAsync(long id, string word, bool goOn)
    {
        var next = (string?)null;
        if (await TryAsync(async () => next = await Targets.SaveWordAsync(Person, id, word == New ? null : word, Input, Seen, Ct), keepTyped: true))
        {
            Flash(T("Words.Saved"));
            return Redirect(goOn && next is not null ? $"/targets/{id}/words/{next}" : $"/targets/{id}/words");
        }

        return await ShowAsync(id, word);
    }

    /// <summary>The page once more, with what was typed.</summary>
    private async Task<IActionResult> ShowAsync(long id, string word)
    {
        await FindAsync(id, word);
        if (Newer)
        {
            Seen = Target.Parts.SeenWord(word);
        }

        return Page();
    }

    private async Task FindAsync(long id, string word)
    {
        await LoadAsync(id);
        if (word != New)
        {
            Row = Target.Parts.Words.Find(word) is { Word: not null } row ? row : throw new NotFoundException();
            HasNext = Target.Parts.Words.Rows.SkipWhile(other => other != Row).Skip(1).Any(other => other.Word is not null);
        }
    }

    private void Fill()
    {
        if (Row is { Word: { } word })
        {
            (Input, Seen) = (new WordInput(word.Word, word.FieldId), Target.Parts.SeenWord(Row.Key));
        }
    }
}
