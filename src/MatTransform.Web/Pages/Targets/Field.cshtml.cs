using System.ComponentModel.DataAnnotations;
using MatTransform.Core.Documents;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>One field of a target. "new" in the address stands for one that is not there yet.</summary>
[Needs(Right.EditProfiles)]
public sealed class FieldModel(TargetService targets) : TargetPage(targets)
{
    private const string New = "new";

    [BindProperty]
    public FieldInput Input { get; set; } = new();

    /// <summary>What the form was filled in with; empty for something new.</summary>
    [BindProperty]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string Seen { get; set; } = "";

    /// <summary>The field as it is stored; nothing for a new one.</summary>
    public FieldRow? Row { get; private set; }

    /// <summary>The place in the list, from 1.</summary>
    public int Place { get; private set; }

    /// <summary>How many outputs have the field.</summary>
    public int Outputs { get; private set; }

    /// <summary>The profiles that fill the field.</summary>
    public IReadOnlyList<string> Drafts { get; private set; } = [];

    /// <summary>What is lost with the field, for the question before that.</summary>
    public string OnDelete => string.Join(' ', new[]
    {
        Outputs == 0 ? T("Fields.Delete.Unused") : PageTexts.CountOf(Outputs, "Fields.Delete.Then"),
        Drafts.Count == 0 ? "" : T(Drafts.Count == 1 ? "Fields.Delete.Profiles.One" : "Fields.Delete.Profiles", string.Join(", ", Drafts.Select(name => T("Value.Text", name)))),
    }).Trim();

    public string Form => $"{Here}/fields/{Row?.Field.Id ?? New}";

    public async Task OnGetAsync(long id, string field)
    {
        await FindAsync(id, field);
        Fill();
    }

    public Task<IActionResult> OnPostSaveAsync(long id, string field) => SaveAsync(id, field, goOn: false);

    public Task<IActionResult> OnPostSaveNextAsync(long id, string field) => SaveAsync(id, field, goOn: true);

    public async Task<IActionResult> OnPostDeleteAsync(long id, string field)
    {
        if (await TryAsync(() => Targets.DeleteFieldAsync(Person, id, field, Seen, Ct), keepTyped: true))
        {
            Flash(T("Fields.Deleted"));
            return Redirect($"/targets/{id}");
        }

        return await ShowAsync(id, field);
    }

    private async Task<IActionResult> SaveAsync(long id, string field, bool goOn)
    {
        var next = (string?)null;
        if (await TryAsync(async () => next = await Targets.SaveFieldAsync(Person, id, field == New ? null : field, Input, Seen, Ct), keepTyped: true))
        {
            Flash(T("Fields.Saved"));
            return Redirect(goOn && next is not null ? $"/targets/{id}/fields/{next}" : $"/targets/{id}");
        }

        return await ShowAsync(id, field);
    }

    /// <summary>The page once more, with what was typed.</summary>
    private async Task<IActionResult> ShowAsync(long id, string field)
    {
        await FindAsync(id, field);
        if (Newer)
        {
            Seen = Target.Parts.SeenField(field);
        }

        return Page();
    }

    private async Task FindAsync(long id, string field)
    {
        await LoadAsync(id);
        if (field == New)
        {
            return;
        }

        Row = Target.Parts.Fields.Find(field) ?? throw new NotFoundException();
        Place = Target.Parts.Fields.Rows.Index().First(row => row.Item == Row).Index + 1;
        Outputs = (await Targets.OutputsOfAsync(Person, id, field, Ct)).Count;
        Drafts = await Targets.ProfilesOfAsync(Person, id, field, Ct);
    }

    private void Fill()
    {
        if (Row is not null)
        {
            (Input, Seen) = (FieldInput.Of(Row, Target.Parts.Words.Of(Row.Field.Id), PageTexts.Language), Target.Parts.SeenField(Row.Field.Id));
        }
    }
}
