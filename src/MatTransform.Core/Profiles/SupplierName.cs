using MatTransform.Core.Documents;

namespace MatTransform.Core.Profiles;

/// <summary>A proposal for the name of a new supplier.</summary>
public static class SupplierName
{
    private static readonly string[] Beginnings = ["preis", "price", "artikel", "article", "katalog", "catalog"];
    private static readonly string[] Words = ["liste", "list", "export", "daten", "data"];

    /// <summary>These stand for nothing else. A supplier may be called May or August, so those only count behind another word.</summary>
    private static readonly string[] Months = ["januar", "january", "februar", "february", "märz", "maerz", "juni", "juli", "july", "september", "oktober", "october", "november", "dezember", "december"];
    private static readonly string[] MaybeMonths = ["jan", "feb", "mär", "mrz", "mar", "march", "apr", "april", "mai", "may", "jun", "june", "jul", "aug", "august", "sep", "sept", "okt", "oct", "nov", "dez", "dec"];

    private static readonly string[] Small = ["und", "and", "von", "of", "für", "for", "der", "the", "de"];

    /// <summary>What stands in the name of the file in front of the first number and is neither the word for a list nor a month: "tannhof_preise_januar_2027.xlsx" is most likely from Tannhof.</summary>
    public static string Of(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var name = Path.GetFileNameWithoutExtension(fileName);
        var words = name.Split([' ', '_', '-', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries).SkipWhile(word => char.IsDigit(word[0]) || IsList(word) || IsOneOf(Months, word)).ToList();
        var last = words.FindIndex(word => word.Any(char.IsDigit));
        var before = last < 0 ? words : [.. words.Take(last), words[last][..words[last].TakeWhile(c => !char.IsDigit(c)).Count()]];
        var own = before.Where(word => word.Length > 0).Index().TakeWhile(one => !IsList(one.Item) && !IsOneOf(Months, one.Item) && (one.Index == 0 || !IsOneOf(MaybeMonths, one.Item))).Select(one => one.Item);
        var found = CleanText.Line(string.Join(' ', own.Select(Capital))) ?? "";
        return found.Length < 2 ? "" : CleanText.Cut(found, Limits.Name - 1);
    }

    /// <summary>A file is called "falkner_farben", the supplier "Falkner Farben". What has a capital letter somewhere is written on purpose, like "mbK", and so are the small words in between.</summary>
    private static string Capital(string word, int place) => (place > 0 && Small.Contains(word)) || word.Any(char.IsUpper) ? word : char.ToUpperInvariant(word[0]) + word[1..];

    private static bool IsList(string word) => Beginnings.Any(part => word.StartsWith(part, StringComparison.OrdinalIgnoreCase)) || IsOneOf(Words, word);

    private static bool IsOneOf(string[] words, string word) => words.Contains(word, StringComparer.OrdinalIgnoreCase);
}
