using System.Globalization;
using System.Text.RegularExpressions;

namespace MatTransform.Engine.Writing;

public static partial class FileNames
{
    private const int Longest = 150;

    /// <summary>Characters Windows does not allow. The engine runs on Linux too, where the framework would only name the slash.</summary>
    private const string Forbidden = "<>:\"/\\|?*";

    /// <param name="pattern">With {datei}, {lieferant}, {datum} and {zeit}. An unknown word in braces stays as it is.</param>
    /// <param name="sourceFile">The name of the file that was read.</param>
    /// <param name="ending">With the point: .csv</param>
    /// <returns>A name that every system takes and that never leads into another folder.</returns>
    public static string Build(string pattern, string sourceFile, string supplier, DateTime now, string ending)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(supplier);
        var name = Words().Replace(pattern, word => word.Groups[1].Value.ToLowerInvariant() switch
        {
            "datei" => Path.GetFileNameWithoutExtension(sourceFile),
            "lieferant" => supplier,
            "datum" => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => now.ToString("HHmm", CultureInfo.InvariantCulture),
        });

        name = string.Concat(name.Select(c => char.IsControl(c) || Forbidden.Contains(c, StringComparison.Ordinal) ? '_' : c)).Trim(' ', '.');
        name = name.Length > Longest ? name[..Longest].TrimEnd(' ', '.') : name;
        if (name.Length == 0)
        {
            name = "export";
        }

        return (Reserved().IsMatch(name) ? "_" + name : name) + ending;
    }

    [GeneratedRegex(@"\{(datei|lieferant|datum|zeit)\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    [GeneratedRegex(@"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Reserved();
}
