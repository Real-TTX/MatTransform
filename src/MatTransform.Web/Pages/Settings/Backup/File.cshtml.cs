using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Backup;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Settings.Backup;

/// <summary>A backup to keep somewhere else.</summary>
[Needs(Right.Manage)]
public sealed class FileModel(BackupService backups) : PersonPage
{
    public IActionResult OnGet(string name) => File(backups.Open(Person, name), "application/octet-stream", name);
}
