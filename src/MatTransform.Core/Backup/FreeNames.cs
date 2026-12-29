using System.Globalization;
using MatTransform.Core.Common;

namespace MatTransform.Core.Backup;

/// <summary>
/// What the things of a backup are called here. They are known by their keys, so something else may have the name already. Then the one from the backup becomes "Tannhof (2)", and it is called that
/// again when the same backup comes once more.
/// </summary>
internal static class FreeNames
{
    /// <param name="file">The names in the backup by their keys.</param>
    /// <param name="taken">The names of everything here that is not in the backup.</param>
    public static IReadOnlyDictionary<string, string> Of(IEnumerable<(string Key, string Name)> file, IEnumerable<string> taken)
    {
        var all = file.ToList();
        var others = taken.Select(NameKey.Of).ToHashSet(StringComparer.Ordinal);
        var used = others.Concat(all.Select(one => NameKey.Of(one.Name))).ToHashSet(StringComparer.Ordinal);
        return all.ToDictionary(one => one.Key, one => others.Contains(NameKey.Of(one.Name)) ? Next(one.Name) : one.Name, StringComparer.Ordinal);

        string Next(string name)
        {
            for (var number = 2; ; number++)
            {
                var end = string.Create(CultureInfo.InvariantCulture, $" ({number})");
                var free = (name.Length + end.Length <= Limits.Name ? name : name[..(Limits.Name - end.Length - (char.IsHighSurrogate(name[Limits.Name - end.Length - 1]) ? 1 : 0))].TrimEnd()) + end;
                if (used.Add(NameKey.Of(free)))
                {
                    return free;
                }
            }
        }
    }
}
