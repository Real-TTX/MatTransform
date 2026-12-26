namespace MatTransform.Web.Infrastructure;

/// <summary>The field for a password, with the eye to look at what was typed. It is typed only once.</summary>
/// <param name="New">Somebody makes up a new one: the rule stands below the field, and the browser offers to remember it.</param>
/// <param name="Label">What stands above the field; nothing means "Password".</param>
public sealed record PasswordField(bool New, bool Focus = false, string Name = "Password", string? Label = null);
