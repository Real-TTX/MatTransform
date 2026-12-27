using MatTransform.Core.Documents;

namespace MatTransform.Core.Profiles;

/// <summary>A proposal for the name of a new supplier.</summary>
public static class SupplierName
{
    private static readonly string[] Beginnings = ["preis", "price", "artikel", "article", "katalog", "catalog"];
    private static readonly string[] Words = ["liste", "list", "export", "daten", "data"];

    /// <summary>What stands in the name of the file in front of the first number and is not the word for a list: "tannhof_preise_2027.xlsx" is most likely from Tannhof.</summary>
    public static string Of(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var name = Path.GetFileNameWithoutExtension(fileName);
        var words = name[..name.TakeWhile(c => !char.IsDigit(c)).Count()].Split([' ', '_', '-', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries).SkipWhile(IsList).TakeWhile(word => !IsList(word));
        var first = CleanText.Line(string.Join(' ', words)) ?? "";
        return first.Length < 2 ? "" : CleanText.Cut(char.ToUpperInvariant(first[0]) + first[1..], Limits.Name - 1);
    }

    private static bool IsList(string word) => Beginnings.Any(part => word.StartsWith(part, StringComparison.OrdinalIgnoreCase)) || Words.Contains(word, StringComparer.OrdinalIgnoreCase);
}
