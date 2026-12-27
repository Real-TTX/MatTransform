using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Profiles;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>Two states of a profile side by side.</summary>
/// <param name="Before">What stands above the left side.</param>
/// <param name="BeforeSub">In small letters below it.</param>
public sealed record ComparedTable(string Before, string After, IReadOnlyList<ComparedPart> Parts, string? BeforeSub = null, string? AfterSub = null);

/// <param name="Before">What the left side does there.</param>
/// <param name="After">What the right one does.</param>
public sealed record ComparedPart(string Name, string Before, string After)
{
    public static IReadOnlyList<ComparedPart> Of(IReadOnlyList<VersionChange> changes, VersionText before, VersionWords oldWords, VersionText after, VersionWords newWords)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return [.. changes.Select(change => new ComparedPart(VersionText.NameOf(change, newWords, oldWords), before.Of(change), after.Of(change)))];
    }
}
