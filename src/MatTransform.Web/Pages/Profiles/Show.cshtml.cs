using MatTransform.Core;
using MatTransform.Core.Bench;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Running;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>One of the seven steps from the list to the files.</summary>
/// <param name="Tags">The most important of its parts.</param>
/// <param name="Place">Where it is changed in the workbench; nothing for the name.</param>
public sealed record ProfileStep(string Icon, string Name, string Text, IReadOnlyList<string> Tags, string? Place, bool IsWrong = false);

/// <summary>One supplier: what becomes of its lists, and what waits.</summary>
[SignedIn]
public sealed class ShowModel(ProfileService profiles, ProfileRemover remover, DraftOpener opener) : PersonPage
{
    private const int MostTags = 3;

    /// <summary>Where somebody wants to go in the workbench, see <see cref="WorkPlace"/>.</summary>
    [BindProperty]
    public string? Place { get; set; }

    public ProfileView Profile { get; private set; } = null!;

    public IReadOnlyList<ProfileStep> Steps { get; private set; } = [];

    public string Here => $"/profiles/{Profile.Id}";

    public bool MayEdit => Person.Can(Right.EditProfiles);

    public bool MayDeliver => Person.Can(Right.Deliver);

    public Task OnGetAsync(long id) => LoadAsync(id);

    public async Task<IActionResult> OnPostOpenAsync(long id)
    {
        var draft = 0L;
        if (await TryAsync(async () => draft = (await opener.OpenProfileAsync(Person, id, Ct)).Id))
        {
            return Redirect($"/workbench/{draft}/{WorkPlace.Read(Place)}");
        }

        await LoadAsync(id);
        return Page();
    }

    /// <summary>Changes that somebody has not saved are not wanted any more.</summary>
    public async Task<IActionResult> OnPostDiscardAsync(long id, long draft, int revision)
    {
        var number = 0;
        if (await TryAsync(async () => number = await opener.DiscardAsync(Person, draft, revision, Ct)))
        {
            Flash(T("Bench.Discarded", number));
            return Redirect($"/profiles/{id}");
        }

        await LoadAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostCopyAsync(long id)
    {
        var copy = 0L;
        if (await TryAsync(async () => copy = await profiles.CopyAsync(Person, id, Ct)))
        {
            Flash(T("Profiles.Copied"));
            return Redirect($"/profiles/{copy}/details");
        }

        await LoadAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id)
    {
        if (await TryAsync(() => remover.DeleteAsync(Person, id, Ct)))
        {
            Flash(T("Profiles.Deleted"));
            return Redirect("/profiles");
        }

        await LoadAsync(id);
        return Page();
    }

    /// <summary>What deleting does, for the question before it.</summary>
    public string DeleteText => T("Profiles.Delete.Then") + (Profile.OpenCount == 0 ? "" : " " + PageTexts.CountOf(Profile.OpenCount, "Profiles.Delete.Open"));

    private async Task LoadAsync(long id)
    {
        Profile = await profiles.GetAsync(Person, id, Ct);
        Steps = StepsOf(Profile);
    }

    private static IReadOnlyList<ProfileStep> StepsOf(ProfileView profile)
    {
        var (content, words, text) = (profile.Content, profile.Words, new VersionText(profile.Content, profile.Words));
        var filled = words.Fields.Rows.Where(row => content.Profile.Fields.FirstOrDefault(mapping => mapping.FieldId == row.Field.Id) is { } mapping && ProfileEdit.IsFilled(mapping)).ToList();
        var named = filled.Where(row => row.Field.Required && ProfileEdit.ColumnOf(content.Profile, row.Field.Id) is not null).Take(MostTags)
            .Select(row => T("Profiles.From", row.Field.Name, PageTexts.ColumnOf(ProfileEdit.ColumnOf(content.Profile, row.Field.Id)!))).ToList();
        return
        [
            new("tag", T("Profiles.Step.Name"), T("Profiles.Step.Name.Text", profile.Name, words.Target ?? T("Profiles.TargetGone")), [], null, words.Target is null),
            new("file-text", T("Bench.Reading"), text.Reading, [], WorkPlace.Reading),
            new("filter", T("Stage.Rows"), content.Profile.RowRules.Count == 0 ? T("Profiles.AllRows") : text.Rules(Stage.Rows), [], "rows"),
            new("columns", T("Bench.Fields"), T("Profiles.Filled", filled.Count, words.Fields.Rows.Count), named.Count > 0 && filled.Count > named.Count ? [.. named, T("Profiles.More", filled.Count - named.Count)] : named, "fields"),
            new("sliders", T("Stage.Result"), text.Rules(Stage.Result), [], "result"),
            new("check-circle", T("Profiles.Step.Check"), profile.CannotCompare ? T("Bench.NextTime.Never") : text.NextTime, [], "output"),
            new("export", T("Bench.Output"), content.Outputs.Count == 0 ? T("Profiles.NoOutput") : string.Join(", ", content.Outputs.Select(key => words.Outputs.GetValueOrDefault(key) ?? T("Profiles.OutputGone"))), [], "output", content.Outputs.All(key => !words.Outputs.ContainsKey(key))),
        ];
    }
}
