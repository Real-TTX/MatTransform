using System.Security.Cryptography;

namespace MatTransform.Core.Documents;

/// <summary>What documents call a target, a field, an output or a rule by. It never changes and is never used again, whatever becomes of the name, and it is the same on every installation.</summary>
public static class Keys
{
    public const int Length = 8;

    /// <summary>The longest one there may be.</summary>
    public const int Longest = 20;

    private const string Signs = "abcdefghijkmnpqrstuvwxyz23456789";

    public static string New() => RandomNumberGenerator.GetString(Signs, Length);
}
