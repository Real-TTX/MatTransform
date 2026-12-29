using MatTransform.Core.Rights;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Settings.People;

/// <summary>What the forms for inviting and for changing somebody have in common.</summary>
/// <param name="Focus">The field in which the cursor starts.</param>
public sealed record PersonFields(string? Name, string? Email, AppRole? Role, string? Focus)
{
    /// <summary>From the smallest role to the largest.</summary>
    public static IReadOnlyList<Choice> Roles => [.. Enum.GetValues<AppRole>().Select(role => new Choice(role.ToString(), PageTexts.Get("Role." + role), PageTexts.Get("RoleText." + role)))];
}
