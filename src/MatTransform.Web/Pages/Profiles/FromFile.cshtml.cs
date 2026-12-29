using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Backup;
using MatTransform.Web.Infrastructure;
using MatTransform.Web.Pages.Settings.Backup;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>Takes over a profile that somebody has saved as a file, here or on another installation. It may change targets and rules too, so it is for whoever may restore a backup.</summary>
[Needs(Right.Manage)]
[RoomForUpload("/profiles/file")]
[RequestSizeLimit(Limits.BackupRequest)]
[RequestFormLimits(MultipartBodyLengthLimit = Limits.BackupRequest)]
[EnableRateLimiting(RateLimits.Upload)]
public sealed class FromFileModel(RestoreService restore) : RestorePage(restore)
{
    public override bool IsProfile => true;

    public override string BackUrl => "/profiles";

    protected override IActionResult Empty() => Page();
}
