using System.Globalization;
using System.Text;

namespace MatTransform.Engine.Mapping;

/// <summary>
/// A name cut into words, so that "Hersteller-Nr." and "Herstellernummer" are the same and "Hersteller" is something else.
/// Two names belong together only when nothing speaks against it: a suggestion that is wrong costs more than one that is missing.
/// </summary>
internal sealed class ColumnName
{
    private const string NumberWord = "nummer";
    private const string ArticleWord = "artikel";

    private static readonly HashSet<string> Number = new(StringComparer.Ordinal) { "nr", "no", "num", "nummer", "number" };

    /// <summary>
    /// Words that change nothing when only one of two names has them. Every other word does: "Preis gültig ab" is no price, "EK Rabatt" is not what one pays,
    /// and the number of the maker is not the number of the article.
    /// </summary>
    private static readonly HashSet<string> Harmless = new(StringComparer.Ordinal)
    {
        "der", "die", "das", "des", "dem", "den", "in", "im", "of", "the", "netto", "net", "eur", "euro", "artikel", "article", "item", "product", "produkt",
        "mm", "cm", "m", "g", "kg", "ml", "l",
    };

    /// <summary>With so many letters two words that differ in one of them are the same word with a typo. Shorter ones are not: Marke and Marge, Weight and Height.</summary>
    private const int LettersForTypo = 8;

    private readonly string[] _words;
    private readonly string _joined;

    private ColumnName(string plain, string[] words)
    {
        Plain = plain;
        _words = words;
        _joined = string.Concat(words);
    }

    public int WordCount => _words.Length;

    /// <summary>Only small letters and digits, ä written as ae.</summary>
    public string Plain { get; }

    public static ColumnName Of(string name)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var plain = new StringBuilder();
        var last = ' ';
        foreach (var c in Unfold(name))
        {
            // "ArtNr" and "VK10" are two words each
            if (!char.IsLetterOrDigit(c) || (char.IsUpper(c) && char.IsLower(last)) || (char.IsLetterOrDigit(last) && char.IsDigit(c) != char.IsDigit(last)))
            {
                Finish();
            }

            if (char.IsLetterOrDigit(c))
            {
                word.Append(char.ToLowerInvariant(c));
                plain.Append(char.ToLowerInvariant(c));
            }

            last = c;
        }

        Finish();
        return new ColumnName(plain.ToString(), [.. words]);

        void Finish()
        {
            if (word.Length == 0)
            {
                return;
            }

            var text = word.ToString();
            word.Clear();
            if (Number.Contains(text))
            {
                // "Art" alone is a kind, "Art.-Nr." is an article
                if (words.Count > 0 && words[^1] == "art")
                {
                    words[^1] = ArticleWord;
                }

                words.Add(NumberWord);
                return;
            }

            if (text == "artikels")
            {
                words.Add(ArticleWord);
                return;
            }

            // Artikelnummer and Herstellernr are two words written as one
            if (text.StartsWith(ArticleWord, StringComparison.Ordinal) && text.Length > ArticleWord.Length + 1)
            {
                words.Add(ArticleWord);
                word.Append(text, ArticleWord.Length, text.Length - ArticleWord.Length);
                Finish();
                return;
            }

            var ending = text.EndsWith(NumberWord, StringComparison.Ordinal) ? NumberWord.Length : text.EndsWith("nr", StringComparison.Ordinal) ? 2 : 0;
            if (ending > 0 && text.Length - ending > 2)
            {
                word.Append(text, 0, text.Length - ending);
                Finish();
                word.Append(NumberWord);
                Finish();
                return;
            }

            words.Add(text);
        }
    }

    /// <summary>The parts of a pattern in any order, each at the start of a word: "ME" is found in Mengeneinheit and not in Name.</summary>
    /// <param name="anywhere">The part may also stand in the middle of a word.</param>
    public bool Has(ColumnName part, bool anywhere) => Array.TrueForAll(part._words, wanted => anywhere
        ? Array.Exists(_words, word => word.Contains(wanted, StringComparison.Ordinal)) || Plain.Contains(wanted, StringComparison.Ordinal)
        : Array.Exists(_words, word => word.StartsWith(wanted, StringComparison.Ordinal)));

    /// <summary>How far apart two names are, null when they do not belong together. Smaller is closer.</summary>
    public int? DistanceTo(ColumnName other)
    {
        if (_joined.Length == 0 || other._joined.Length == 0)
        {
            return null;
        }

        if (_joined == other._joined)
        {
            return 0;
        }

        // the third price never takes the column of the second one
        if (!_words.Where(IsNumber).SequenceEqual(other._words.Where(IsNumber)))
        {
            return null;
        }

        var (small, big) = _words.Length <= other._words.Length ? (_words, other._words) : (other._words, _words);
        if (small.Any(word => word.Length > 1 && !IsNumber(word)) && small.All(big.Contains))
        {
            var more = big.Except(small).ToList();
            return more.TrueForAll(word => Harmless.Contains(word) || (word == "unit" && IsInFrontOfPrice(big))) ? 10 + more.Count : null;
        }

        var typos = 0;
        for (var i = 0; i < big.Length; i++)
        {
            var typo = big.Length != small.Length ? 2 : small[i] == big[i] ? 0 : Math.Min(small[i].Length, big[i].Length) < LettersForTypo ? 2 : Typos(small[i], big[i], 1);
            if (typo > 1)
            {
                return null;
            }

            typos += typo;
        }

        return 100 + typos;
    }

    /// <summary>A unit price is a price, a price unit is none.</summary>
    private static bool IsInFrontOfPrice(string[] words) => Array.IndexOf(words, "unit") is var at && at + 1 < words.Length && words[at + 1] is ("price" or "preis");

    private static bool IsNumber(string word) => char.IsDigit(word[0]);

    private static string Unfold(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        foreach (var c in name.Normalize(NormalizationForm.FormC))
        {
            text.Append(c switch
            {
                'ä' => "ae",
                'ö' => "oe",
                'ü' => "ue",
                'Ä' => "Ae",
                'Ö' => "Oe",
                'Ü' => "Ue",
                'ß' => "ss",
                _ => c.ToString(),
            });
        }

        // é loses its accent
        return string.Concat(text.ToString().Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
    }

    /// <summary>The number of letters to change, add or take away; more than <paramref name="most"/> is not counted to the end.</summary>
    private static int Typos(string a, string b, int most)
    {
        if (Math.Abs(a.Length - b.Length) > most)
        {
            return int.MaxValue;
        }

        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1)));
            }
        }

        return row[b.Length];
    }
}
