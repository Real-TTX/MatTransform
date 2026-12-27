using MatTransform.Core.Common;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Deliveries;

/// <summary>What the files of a delivery are called. All outputs of the profile are looked at together: a file has the same name whether the others are written with it or not.</summary>
public static class OutputNames
{
    /// <returns>The names by the keys of the outputs. Where two would be the same, the name of the output is part of them.</returns>
    public static IReadOnlyDictionary<string, string> Of(IReadOnlyList<RunOutput> outputs, string sourceFile, string supplier, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        var names = outputs.Select(output => (output.Key, output.Name, output.Output, File: Build(output.Output, output.Output.FileName))).ToList();
        var twice = names.GroupBy(one => NameKey.Of(one.File)).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var used = new List<string>();
        return names.ToDictionary(one => one.Key, one =>
        {
            used.Add(Free(twice.Contains(NameKey.Of(one.File)) ? Build(one.Output, $"{one.Output.FileName} {one.Name}") : one.File, used));
            return used[^1];
        }, StringComparer.Ordinal);

        string Build(Output output, string pattern) => FileNames.Build(pattern, sourceFile, supplier, now, output.Format.FileEnding);
    }

    /// <summary>The name with a number behind it when it is taken.</summary>
    public static string Free(string name, IReadOnlyCollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var (stem, ending) = (Path.GetFileNameWithoutExtension(name), Path.GetExtension(name));
        return Enumerable.Range(2, taken.Count + 1).Select(number => $"{stem} ({number}){ending}").Prepend(name).First(one => !taken.Any(other => NameKey.Same(other, one)));
    }
}
