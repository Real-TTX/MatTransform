namespace MatTransform.Core.Accounts;

/// <summary>What somebody can choose instead of following the system.</summary>
public static class Themes
{
    public const string Light = "light";
    public const string Dark = "dark";

    /// <summary>Light or dark; empty for everything else, which follows the system.</summary>
    public static string? Read(string? text) => text is Light or Dark ? text : null;
}
