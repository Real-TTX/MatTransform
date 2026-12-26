namespace MatTransform.Core.Accounts;

/// <summary>How somebody is addressed. A name is one text, as the person wrote it, so this is a good guess and leaves the name out when it is in doubt.</summary>
public static class PersonName
{
    private const int LongestFirst = 20;

    /// <summary>A name as it was typed.</summary>
    /// <exception cref="RuleException">There is none, or it is too long.</exception>
    public static string Read(string? name)
    {
        name = name?.Trim();
        return string.IsNullOrEmpty(name) || name.Any(char.IsControl) ? throw new RuleException("Rule.Name", "Name")
            : name.Length > Limits.PersonName ? throw new RuleException("Rule.TooLong", "Name", Limits.PersonName) : name;
    }

    /// <summary>The first name for a greeting. Nothing when it cannot be told: behind a title alone stands a family name, and a very long word breaks the line.</summary>
    public static string? First(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var all = Split(name);
        var parts = WithoutTitles(all);
        return parts.Length == 0 || parts[0].Length > LongestFirst || (parts.Length == 1 && all.Length > 1) ? null : parts[0];
    }

    /// <summary>The name without what stands before it, like "Dr." or "Dipl.-Ing.".</summary>
    public static string Plain(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return WithoutTitles(Split(name)) is { Length: > 0 } parts ? string.Join(' ', parts) : name;
    }

    private static string[] Split(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A comma ends a family name that stands in front: "Beispiel, Ada".</summary>
    private static string[] WithoutTitles(string[] parts) => [.. parts.SkipWhile(part => part[^1] is '.' or ',')];
}
