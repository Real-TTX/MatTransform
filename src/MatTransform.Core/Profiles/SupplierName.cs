using MatTransform.Core.Documents;

namespace MatTransform.Core.Profiles;

/// <summary>A proposal for the name of a new supplier.</summary>
public static class SupplierName
{
    private static readonly string[] Beginnings = ["preis", "price", "artikel", "article", "katalog", "catalog"];
    private static readonly string[] Words = ["liste", "list", "export", "daten", "data"];

    private static readonly string[] Small = ["und", "and", "von", "of", "für", "for", "der", "the", "de"];

    /// <summary>What stands in the name of the file in front of the first number and is not the word for a list: "tannhof_preise_2027.xlsx" is most likely from Tannhof.</summary>
    public static string Of(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var name = Path.GetFileNameWithoutExtension(fileName);
        var words = name[..name.TakeWhile(c => !char.IsDigit(c)).Count()].Split([' ', '_', '-', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries).SkipWhile(IsList).TakeWhile(word => !IsList(word));
        var found = CleanText.Line(string.Join(' ', words.Select(Capital))) ?? "";
        return found.Length < 2 ? "" : CleanText.Cut(found, Limits.Name - 1);
    }

    /// <summary>A file is called "falkner_farben", the supplier "Falkner Farben". What has a capital letter somewhere is written on purpose, like "mbK", and so are the small words in between.</summary>
    private static string Capital(string word, int place) => (place > 0 && Small.Contains(word)) || word.Any(char.IsUpper) ? word : char.ToUpperInvariant(word[0]) + word[1..];

    private static bool IsList(string word) => Beginnings.Any(part => word.StartsWith(part, StringComparison.OrdinalIgnoreCase)) || Words.Contains(word, StringComparer.OrdinalIgnoreCase);
}
