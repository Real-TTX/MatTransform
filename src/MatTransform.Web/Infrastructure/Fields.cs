namespace MatTransform.Web.Infrastructure;

/// <summary>The field for an e-mail address, with the message for one that is none.</summary>
/// <param name="Autocomplete">What the browser offers: "username" where somebody signs in, else "email".</param>
/// <param name="Label">What stands above the field; nothing means "E-mail".</param>
/// <param name="Required">What the message says when it is empty; nothing asks for the own address.</param>
public sealed record EmailField(string? Value, bool Focus, string Autocomplete, string? Label = null, string? Required = null);

/// <summary>The field for a password, with the eye to look at what was typed. It is typed only once.</summary>
/// <param name="New">Somebody makes up a new one: the rule stands below the field, and the browser offers to remember it.</param>
/// <param name="Label">What stands above the field; nothing means "Password".</param>
/// <param name="Required">What the message says when it is empty.</param>
public sealed record PasswordField(bool New, bool Focus, string Name = "Password", string? Label = null, string? Required = null);

/// <summary>A link that is shown once, for handing it over.</summary>
/// <param name="Text">What to do with it.</param>
public sealed record OnceLink(string Text, string Url);
