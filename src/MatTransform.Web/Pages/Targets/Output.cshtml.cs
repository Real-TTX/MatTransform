using System.ComponentModel.DataAnnotations;
using MatTransform.Core.Documents;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Targets;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>One output with its file as it will look. "new" in the address stands for one that is not there yet.</summary>
[Needs(Right.EditProfiles)]
public sealed class OutputModel(OutputService outputs, WorkbenchService bench) : PersonPage
{
    /// <summary>The choice that adds all fields which are still missing.</summary>
    public const string AllOthers = "*";

    private const string New = "new";

    [BindProperty]
    public OutputInput Input { get; set; } = new();

    /// <summary>The keys of the fields in their order. Lists that are not empty at the start are not filled in from a form, so they stand here on their own.</summary>
    [BindProperty]
    public List<string> Fields { get; set; } = [];

    /// <summary>The field that somebody has chosen to add.</summary>
    [BindProperty]
    public string? Add { get; set; }

    /// <summary>The field that somebody takes out.</summary>
    [BindProperty]
    public string? Remove { get; set; }

    /// <summary>The profile that needs the output, when somebody comes from the workbench. It leads back there.</summary>
    [BindProperty(SupportsGet = true)]
    public long? Draft { get; set; }

    /// <summary>What the form was filled in with; empty for something new.</summary>
    [BindProperty]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string Seen { get; set; } = "";

    public OutputView View { get; private set; } = null!;

    /// <summary>The name of the output as it is stored; nothing for a new one.</summary>
    public string? Stored { get; private set; }

    public FormPreview Preview { get; private set; } = null!;

    public string Here { get; private set; } = "";

    public string Target { get; private set; } = "";

    /// <summary>Somebody wanted to delete it although profiles still make this file.</summary>
    public bool IsStuck { get; private set; }

    /// <summary>The fields in the file.</summary>
    public IReadOnlyList<FieldRow> Chosen { get; private set; } = [];

    /// <summary>The fields that are not in the file.</summary>
    public IReadOnlyList<FieldRow> Others { get; private set; } = [];

    public async Task OnGetAsync(long id, string output)
    {
        await LoadAsync(id, output);
        Fill();
        await DrawAsync(id);
    }

    public async Task<IActionResult> OnPostSaveAsync(long id, string output)
    {
        var key = "";
        if (await TryAsync(async () => key = await outputs.SaveAsync(Person, id, Number(output), Input with { Fields = Fields }, Seen, Ct), keepTyped: true))
        {
            Flash(T("Outputs.Saved"));
            if (Draft is not { } draft)
            {
                return Redirect($"/targets/{id}/outputs");
            }

            await TryAsync(() => bench.AddOutputAsync(Person, draft, key, Ct)); // the output is there either way, and somebody can tick it
            return Redirect(Back(id));
        }

        return await ShowAsync(id, output);
    }

    /// <param name="asked">Whether the page has asked first. It does not while the output is in use, and by now that may be over.</param>
    public async Task<IActionResult> OnPostDeleteAsync(long id, string output, bool asked = true)
    {
        await LoadAsync(id, output);
        IsStuck = View.UsedBy.Count > 0;
        if (IsStuck || !asked)
        {
            await DrawAsync(id);
            return Page();
        }

        if (await TryAsync(() => outputs.DeleteAsync(Person, id, Number(output) ?? throw new NotFoundException(), Seen, Ct), keepTyped: true))
        {
            Flash(T("Outputs.Deleted"));
            return Redirect($"/targets/{id}/outputs");
        }

        return await ShowAsync(id, output);
    }

    /// <summary>The file for what is typed right now.</summary>
    public Task<IActionResult> OnPostPreviewAsync(long id, string output) => ShowAsync(id, output);

    public async Task<IActionResult> OnPostAddAsync(long id, string output)
    {
        await LoadAsync(id, output);
        Fields.AddRange(View.Fields.Rows.Select(row => row.Field.Id).Where(key => (Add == AllOthers || key == Add) && !Fields.Contains(key)));
        ModelState.Remove(nameof(Add)); // the select is empty again
        await DrawAsync(id);
        return Page();
    }

    public Task<IActionResult> OnPostRemoveAsync(long id, string output)
    {
        Fields.RemoveAll(key => key == Remove);
        return ShowAsync(id, output);
    }

    /// <summary>Where somebody comes from.</summary>
    public string Back(long target) => Draft is { } draft ? $"/workbench/{draft}/output" : $"/targets/{target}/outputs";

    /// <summary>The page once more, with what was typed.</summary>
    private async Task<IActionResult> ShowAsync(long id, string output)
    {
        await LoadAsync(id, output);
        if (Newer)
        {
            Seen = View.Seen;
        }

        await DrawAsync(id);
        return Page();
    }

    private async Task LoadAsync(long id, string output)
    {
        View = await outputs.GetAsync(Person, id, Number(output), Ct);
        (Target, Here) = ($"/targets/{id}", $"/targets/{id}/outputs/{output}");
        Stored = output == New ? null : View.Input.Name;
    }

    private void Fill() => (Input, Fields, Seen) = (View.Input, [.. View.Input.Fields], View.Seen);

    private async Task DrawAsync(long id)
    {
        Chosen = [.. Fields.Distinct().Select(View.Fields.Find).OfType<FieldRow>()]; // a field may be gone since the page was opened
        Others = [.. View.Fields.Rows.Except(Chosen)];
        Fields = [.. Chosen.Select(row => row.Field.Id)];
        try
        {
            Preview = new FormPreview(await outputs.PreviewAsync(Person, id, Input with { Fields = Fields }, Ct), null, Input.Format);
        }
        catch (RuleException ex)
        {
            Preview = new FormPreview(null, T(ex.Key, [.. ex.Values]), Input.Format, Waiting: ex.OnlyMissing);
        }
    }

    private static long? Number(string output) => output == New ? null : long.TryParse(output, out var number) ? number : throw new NotFoundException();
}
