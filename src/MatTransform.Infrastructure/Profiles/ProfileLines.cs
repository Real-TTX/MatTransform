using MatTransform.Core;
using MatTransform.Core.Common;
using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Profiles;

/// <summary>Questions about all profiles, those that are used and those that somebody is making.</summary>
internal static class ProfileLines
{
    /// <summary>
    /// What new lists are calculated with, and what somebody is changing at the moment. The drafts are read first: one that is saved in between then stands in both lists, and never in none.
    /// </summary>
    public static async Task<IReadOnlyList<NamedProfile>> AllAsync(AppDbContext db, CancellationToken cancel)
    {
        var drafts = await db.Drafts.AsNoTracking().ToListAsync(cancel);
        var saved = await db.Profiles.Join(db.Versions, profile => profile.CurrentVersionId, version => version.Id, (profile, version) => new { profile.Name, version.Content, profile.Id }).AsNoTracking().ToListAsync(cancel);
        return [.. saved.Select(one => new NamedProfile(one.Name, one.Content, Profile: one.Id)).Concat(drafts.Select(draft => new NamedProfile(draft.Name, draft.Content, Draft: draft.Id))).OrderBy(one => one.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The name of a supplier that nobody uses yet.</summary>
    /// <param name="except">The draft that has it now.</param>
    /// <param name="own">The profile that has it now.</param>
    /// <exception cref="RuleException">There is no name, or it is taken.</exception>
    public static async Task<string> SupplierAsync(AppDbContext db, string? typed, long? except, CancellationToken cancel, long? own = null)
    {
        var name = Typed.Name(typed, "Rule.SupplierMissing", "Name");
        var key = NameKey.Of(name);
        var taken = db.Drafts.Where(x => x.Id != except && x.ProfileId == null && x.NameKey == key).Select(x => x.Id).Concat(db.Profiles.Where(x => x.Id != own && x.NameKey == key).Select(x => x.Id));
        return await taken.AnyAsync(cancel) ? throw new RuleException("Rule.SupplierTaken", "Name") : name;
    }
}
