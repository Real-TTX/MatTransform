using MatTransform.Core.Settings;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Settings;

/// <summary>What holds for the whole installation.</summary>
public sealed class SettingService(AppDbContext db)
{
    public Task<Setting> GetAsync(CancellationToken cancel = default) => db.Settings.AsNoTracking().SingleAsync(cancel);
}
