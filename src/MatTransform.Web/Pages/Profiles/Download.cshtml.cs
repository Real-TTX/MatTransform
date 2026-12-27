using MatTransform.Core.Rights;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Backup;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>One profile as a file, with its target and its rules. Another installation can take it in where backups are restored.</summary>
[Needs(Right.EditProfiles)]
public sealed class DownloadModel(BackupService backups) : PersonPage
{
    public async Task<IActionResult> OnGetAsync(long id)
    {
        var (supplier, file) = await backups.ProfileAsync(Person, id, Ct);
        return File(file, "application/octet-stream", FileNames.Build(T("Profiles.ToFile.Name", supplier), "", "", UiDates.Local(DateTime.UtcNow), ".json"));
    }
}
