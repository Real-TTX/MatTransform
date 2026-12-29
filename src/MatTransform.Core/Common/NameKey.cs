using System.Text;

namespace MatTransform.Core.Common;

/// <summary>Names that people give. Two that differ only in capital letters are the same one.</summary>
public static class NameKey
{
    /// <summary>What the database compares.</summary>
    public static string Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    public static bool Same(string one, string other) => Of(one) == Of(other);
}
