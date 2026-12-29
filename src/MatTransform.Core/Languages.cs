namespace MatTransform.Core;

/// <summary>The languages of MatTransform.</summary>
public static class Languages
{
    public const string German = "de";
    public const string English = "en";

    public static IReadOnlyList<string> All { get; } = [German, English];

    /// <summary>What the language calls itself.</summary>
    public static string Name(string code) => code == English ? "English" : "Deutsch";

    /// <summary>One of <see cref="All"/>; German for everything else.</summary>
    public static string Read(string? code) => All.FirstOrDefault(known => string.Equals(known, code?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? German;
}
