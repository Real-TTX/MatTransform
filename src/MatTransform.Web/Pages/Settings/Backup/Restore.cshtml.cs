using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Backup;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatTransform.Web.Pages.Settings.Backup;

/// <summary>What a backup would change, and the way to do it.</summary>
[Needs(Right.Manage)]
[RoomForUpload("/settings/backup")]
[RequestSizeLimit(Limits.BackupRequest)]
[RequestFormLimits(MultipartBodyLengthLimit = Limits.BackupRequest)]
[EnableRateLimiting(RateLimits.Upload)]
public sealed class RestoreModel(RestoreService restore) : RestorePage(restore)
{
    public override bool IsProfile => false;

    public override string BackUrl => "/settings/backup";

    protected override IActionResult Empty() => Redirect(BackUrl); // the place for a file is there
}
