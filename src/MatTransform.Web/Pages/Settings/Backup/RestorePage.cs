using MatTransform.Core.Backup;
using MatTransform.Infrastructure.Backup;
using MatTransform.Web.Infrastructure;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.Backup;

/// <summary>Shows what a file would change, and does it. A backup and the file of one profile have a page each, which speak of other things.</summary>
public abstract class RestorePage(RestoreService restore) : PersonPage
{
    private const int MostNames = 5;

    /// <summary>The file of a profile and not a backup.</summary>
    public abstract bool IsProfile { get; }

    /// <summary>The way back.</summary>
    public abstract string BackUrl { get; }

    /// <summary>One from the list.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Name { get; set; }

    /// <summary>One that somebody has sent.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Sent { get; set; }

    /// <summary>What the page has shown.</summary>
    [BindProperty]
    public string? Seen { get; set; }

    [BindProperty]
    public IReadOnlyList<RestoreArea>? Areas { get; set; }

    /// <summary>Nothing when there is no file to look at.</summary>
    public RestoreView? View { get; private set; }

    public bool HasNews => View!.Areas.Any(area => area.HasNews);

    protected override string OvertakenText => T("Restore.Meanwhile");

    /// <summary>At first everything is chosen, except for what one profile would change for all the others that use it too.</summary>
    public bool IsWanted(AreaCount area)
    {
        ArgumentNullException.ThrowIfNull(area);
        return Seen is null || Overtaken ? !IsShared(area) : Areas?.Contains(area.Area) == true;
    }

    public bool IsShared(AreaCount area)
    {
        ArgumentNullException.ThrowIfNull(area);
        return IsProfile && area is { Changed: > 0, Area: not RestoreArea.Profiles };
    }

    /// <summary>The first names, like "Falkner, Pellin und 12 weitere".</summary>
    public static string NamesOf(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var first = string.Join(", ", names.Take(MostNames));
        return names.Count <= MostNames ? first : T("Restore.More", first, UiHtml.Number(names.Count - MostNames));
    }

    /// <summary>What becomes of the number of deliveries that stay; nothing when both are the same.</summary>
    public string? KeepText => View!.Keep switch
    {
        null => null,
        { IsLower: true } keep => keep.Here == 0 ? T("Restore.Keep.AllStay", keep.File) : T("Restore.Keep.Stays", keep.Here, keep.File),
        { } keep when keep.Here != keep.File => keep.File == 0 ? T("Restore.Keep.AllThen", keep.Here) : T("Restore.Keep.Changes", keep.Here, keep.File),
        _ => null,
    };

    public async Task<IActionResult> OnGetAsync()
    {
        if (Name is null && Sent is null)
        {
            return Empty();
        }

        await LookAsync();
        var other = View is { } view && view.Supplier is not null != IsProfile;
        return other ? Redirect($"{(IsProfile ? BackupUrl : ProfileUrl)}?sent={Sent}") : Page(); // it is a file for the other page
    }

    public async Task<IActionResult> OnPostSendAsync(IFormFile? file)
    {
        if (file is null)
        {
            return Redirect(BackUrl);
        }

        string? sent = null;
        await using var content = file.OpenReadStream();
        return await TryAsync(async () => sent = await restore.ReceiveAsync(Person, content, Ct)) ? Redirect($"{(IsProfile ? ProfileUrl : BackupUrl)}?sent={sent}") : Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var done = new RestoreDone(0, 0);
        if (await TryAsync(async () => done = await restore.RestoreAsync(Person, new RestoreSource(Name, Sent), (Areas ?? []).ToHashSet(), Seen ?? "", Ct)))
        {
            Flash(IsProfile ? T("Take.Done") : T("Restore.Done", UiHtml.Number(done.New), UiHtml.Number(done.Changed)));
            return Redirect(done.Profile is { } profile ? $"/profiles/{profile}" : BackUrl);
        }

        await LookAsync();
        return Page();
    }

    /// <summary>Without a file.</summary>
    protected abstract IActionResult Empty();

    private const string BackupUrl = "/settings/backup/restore";
    private const string ProfileUrl = "/profiles/file";

    /// <summary>Also after something went wrong: the table with what holds now belongs to the message.</summary>
    private async Task LookAsync()
    {
        try
        {
            View = await restore.LookAsync(Person, new RestoreSource(Name, Sent), Ct);
        }
        catch (RuleException) when (!ModelState.IsValid)
        {
            // the page says already what is wrong
        }
        catch (RuleException ex)
        {
            AddError(null, T(ex.Key, [.. ex.Values]));
        }
    }
}
