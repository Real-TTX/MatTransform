using MatTransform.Core.Settings;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Files;

/// <summary>
/// Sees to it that the database and the folder with the files belong together: both carry the same number. With another database the app would take the files for left over ones, and
/// new deliveries would get the numbers of old ones.
/// </summary>
public sealed class FolderOwner(AppDbContext db, FixedSettings settings)
{
    internal const string Mark = "installation";

    /// <exception cref="DatabaseStartException">The files belong to another database.</exception>
    public async Task ClaimAsync(CancellationToken cancel = default)
    {
        var mark = Path.Combine(settings.DataFolder, Mark);
        var number = await db.Settings.Where(x => x.Id == Setting.Only).Select(x => x.Installation).SingleAsync(cancel);
        if (File.Exists(mark))
        {
            if (!Guid.TryParse(await File.ReadAllTextAsync(mark, cancel), out var known) || known != number)
            {
                throw new DatabaseStartException($"The files in {settings.DataFolder} belong to another database. Nothing was changed. Connect that database, or use an empty folder. If they belong together after all, delete {mark}.");
            }

            return;
        }

        if (number is null)
        {
            number = Guid.NewGuid();
            await db.Settings.Where(x => x.Id == Setting.Only).ExecuteUpdateAsync(set => set.SetProperty(x => x.Installation, number), cancel);
        }

        var written = mark + ".new"; // a full disk leaves no half of it behind
        await File.WriteAllTextAsync(written, number.ToString(), cancel);
        File.Move(written, mark, overwrite: true);
    }
}
