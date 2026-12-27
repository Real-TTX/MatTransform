using MatTransform.Core.Backup;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Backup;
using MatTransform.Web.Infrastructure;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.Settings.Backup;

/// <summary>What a backup would change, and the way to do it.</summary>
[Needs(Right.Manage)]
[RoomForUpload("/settings/backup")]
[RequestSizeLimit(Limits.BackupRequest)]
[RequestFormLimits(MultipartBodyLengthLimit = Limits.BackupRequest)]
[EnableRateLimiting(RateLimits.Upload)]
public sealed class RestoreModel(RestoreService restore) : PersonPage
{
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

    /// <summary>Nothing when there is no backup to look at.</summary>
    public RestoreView? View { get; private set; }

    public bool HasNews => View!.Areas.Any(area => area.HasNews);

    /// <summary>At first everything is chosen.</summary>
    public bool IsWanted(AreaCount area)
    {
        ArgumentNullException.ThrowIfNull(area);
        return Seen is null || Overtaken || Areas?.Contains(area.Area) == true;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Name is null && Sent is null)
        {
            return Redirect("/settings/backup");
        }

        await LookAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostSendAsync(IFormFile? file)
    {
        if (file is null)
        {
            return Redirect("/settings/backup");
        }

        string? sent = null;
        await using var content = file.OpenReadStream();
        return await TryAsync(async () => sent = await restore.ReceiveAsync(Person, content, Ct)) ? Redirect("/settings/backup/restore?sent=" + sent) : Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var done = new RestoreDone(0, 0);
        if (await TryAsync(async () => done = await restore.RestoreAsync(Person, new RestoreSource(Name, Sent), (Areas ?? []).ToHashSet(), Seen ?? "", Ct)))
        {
            Flash(T("Restore.Done", UiHtml.Number(done.New), UiHtml.Number(done.Changed)));
            return Redirect("/settings/backup");
        }

        await LookAsync();
        return Page();
    }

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
