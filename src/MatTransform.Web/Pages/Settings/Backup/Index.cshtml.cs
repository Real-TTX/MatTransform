using System.Globalization;
using MatTransform.Core.Rights;
using MatTransform.Core.Settings;
using MatTransform.Infrastructure.Backup;
using MatTransform.Web.Infrastructure;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.Backup;

/// <summary>The backups, the way back from one, and how long deliveries stay.</summary>
[Needs(Right.Manage)]
public sealed class IndexModel(BackupService backups) : PersonPage
{
    /// <summary>So many are enough for most. The others are one click away.</summary>
    private const int Shown = 5;

    public BackupView View { get; private set; } = null!;

    public IReadOnlyList<BackupLine> Lines { get; private set; } = [];

    /// <summary>How many finished deliveries of a supplier stay.</summary>
    [BindProperty]
    public string? Keep { get; set; }

    /// <summary>The person has read how many deliveries go.</summary>
    [BindProperty]
    public bool IsSure { get; set; }

    /// <summary>So many deliveries go with the new number. Nothing was changed yet: the page asks first.</summary>
    public int? Going { get; private set; }

    public static IReadOnlyList<Choice> KeepChoices => [.. Setting.KeepChoices.Select(number => new Choice(number.ToString(CultureInfo.InvariantCulture), number == 0 ? T("Keep.All") : T("Keep.Last", number)))];

    public async Task OnGetAsync(bool all = false)
    {
        View = await backups.ViewAsync(Person, Ct);
        Lines = all ? View.Backups : [.. View.Backups.Take(Shown)];
        Keep ??= View.KeepDeliveries.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>When one was made, by the clock on the wall as its name says it.</summary>
    public static string At(BackupLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return PageTexts.TimeOf(TimeZoneInfo.ConvertTimeToUtc(UiDates.Zone.IsInvalidTime(line.At) ? line.At.AddHours(1) : line.At, UiDates.Zone));
    }

    public Task<IActionResult> OnPostMakeAsync() => ChangeAsync(() => backups.MakeAsync(Person, Ct), T("Backup.Made"));

    public Task<IActionResult> OnPostDeleteAsync(string name) => ChangeAsync(() => backups.DeleteAsync(Person, name, Ct), T("Backup.Deleted"));

    public async Task<IActionResult> OnPostKeepAsync()
    {
        var number = int.TryParse(Keep, NumberStyles.None, CultureInfo.InvariantCulture, out var typed) ? typed : -1;
        return await ChangeAsync(async () => Going = await backups.SaveKeepAsync(Person, number, IsSure, Ct), T("Page.Saved"));
    }

    private async Task<IActionResult> ChangeAsync(Func<Task> change, string done)
    {
        if (await TryAsync(change) && Going is null)
        {
            Flash(done);
            return Redirect("/settings/backup");
        }

        await OnGetAsync();
        return Page();
    }
}
