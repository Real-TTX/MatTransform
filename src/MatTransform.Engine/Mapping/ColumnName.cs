using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MatTransform.Engine.Reading;

namespace MatTransform.Engine.Mapping;

/// <summary>
/// A name cut into words, so that "Hersteller-Nr." and "Herstellernummer" are the same and "Hersteller" is something else.
/// Two names belong together only when nothing speaks against it: a suggestion that is wrong costs more than one that is missing.
/// </summary>
internal sealed partial class ColumnName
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
        "der", "die", "das", "des", "dem", "den", "in", "im", "of", "the", "netto", "net", "eur", "euro",
    };

    /// <summary>As harmless as the words above, but behind a maker they stand for a number: "Lieferant Artikel" is not the name of the supplier.</summary>
    private static readonly HashSet<string> Article = new(StringComparer.Ordinal) { ArticleWord, "article", "item", "product", "produkt" };
    private static readonly HashSet<string> Makers = new(StringComparer.Ordinal) { "hersteller", "lieferant", "manufacturer", "supplier", "vendor", "maker" };

    /// <summary>In what something is measured. A price per kilo is another price, though, and a weight per metre another weight.</summary>
    private static readonly HashSet<string> Units = new(StringComparer.Ordinal) { "mm", "cm", "m", "m²", "m³", "g", "kg", "ml", "l" };

    /// <summary>With one of these words the order counts: Stück pro Karton is not Karton pro Stück, and a price unit is no unit price.</summary>
    private static readonly HashSet<string> Ordering = new(StringComparer.Ordinal) { "unit", "einheit", "pro", "per", "je" };

    /// <summary>With so many letters a word with one too many, one too few or two that changed places is a typo. Shorter ones are not: Marke and Marge, Weight and Height.</summary>
    private const int LettersForTypo = 8;

    /// <summary>One wrong letter makes other words even of longer ones: Lieferant and Lieferart, Lagerart and Lagerort.</summary>
    private const int LettersForWrongLetter = 11;

    private readonly string[] _words;
    private readonly string _joined;
    private readonly bool _isGtin;
    private readonly bool _isShortPrice;

    /// <summary>The signs €, $, £ and % in the name, also when they are written as words.</summary>
    private readonly string _signs;

    private ColumnName(string plain, string signs, string[] words)
    {
        Plain = plain;
        _signs = signs;
        _words = words;
        _joined = string.Concat(words);
        _isGtin = words.Any(word => word is "ean" or "gtin");
        _isShortPrice = words.Any(word => word is "ek" or "vk" or "uvp");
        IsCode = _isGtin || words.Any(word => word is NumberWord or "code" or "sku");
    }

    public int WordCount => _words.Length;

    /// <summary>In small letters, Nr. and No. as nummer.</summary>
    public IReadOnlyList<string> Words => _words;

    /// <summary>Only small letters and digits, ä written as ae.</summary>
    public string Plain { get; }

    /// <summary>The name of an article number, an EAN or another code.</summary>
    public bool IsCode { get; }

    /// <summary>The numbers in the name, ready to be sorted.</summary>
    public string Numbers => string.Concat(_words.Where(IsNumber).Select(number => number.PadLeft(20, '0')));

    /// <summary>What two names have in common that only differ in a number: Bezeichnung 1 and Bezeichnung 2.</summary>
    public string WithoutNumbers => string.Join(' ', _words.Where(word => !IsNumber(word)).Append(_signs));

    /// <summary>One discount is in €, the other one in %.</summary>
    public bool Contradicts(ColumnName other) => _signs.Length > 0 && other._signs.Length > 0 && _signs != other._signs;

    public bool HasSameSigns(ColumnName other) => _signs == other._signs;

    public static ColumnName Of(string name)
    {
        // Breite (B) is only the width
        name = Initial().Replace(name, "$1");
        var words = new List<string>();
        var signs = new HashSet<char>();
        var word = new StringBuilder();
        var plain = new StringBuilder();
        var last = ' ';
        foreach (var c in Unfold(name))
        {
            // m² is another unit than m
            var isPart = char.IsLetterOrDigit(c) || c is '²' or '³';
            _ = c is '€' or '$' or '£' or '%' && signs.Add(c);

            // "ArtNr" and "VK10" are two words each
            if (!isPart || (char.IsUpper(c) && char.IsLower(last)) || (char.IsLetterOrDigit(last) && char.IsDigit(c) != char.IsDigit(last)))
            {
                Finish();
            }

            if (isPart)
            {
                word.Append(char.ToLowerInvariant(c));
                plain.Append(char.ToLowerInvariant(c));
            }

            last = c;
        }

        Finish();
        foreach (var sign in words.Select(SignOf).OfType<char>())
        {
            signs.Add(sign);
        }

        return new ColumnName(plain.ToString(), string.Concat(signs.Order()), [.. words]);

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

    /// <summary>
    /// How well a part of a pattern fits, smaller is better: 0 for whole words, as VE in "VE Stück", 1 for the end of a word, as preis in Listenpreis, 2 for anything else,
    /// as VE in Verkaufspreis.
    /// </summary>
    public int RankOf(ColumnName part, bool anywhere) => part._words.Max(wanted =>
        _words.Contains(wanted) ? 0 : anywhere && Array.Exists(_words, word => word.EndsWith(wanted, StringComparison.Ordinal)) ? 1 : 2);

    /// <summary>The word "netto" is missing, so the price is only a net one when nothing speaks against it.</summary>
    public bool LacksNet(ColumnName wanted) => wanted._words.Any(IsNet) && !_words.Any(IsNet) && _words.Any(ValueName.IsPriceWord);

    /// <summary>With a discount beside it a price is the one before the discount.</summary>
    public bool IsDiscount => _words.Any(word => word.StartsWith("rabatt", StringComparison.Ordinal) || word is "discount" or "nachlass");

    /// <summary>How far apart two names are, null when they do not belong together. Smaller is closer.</summary>
    public int? DistanceTo(ColumnName other)
    {
        if (_joined.Length == 0 || other._joined.Length == 0 || Contradicts(other))
        {
            return null;
        }

        if (_joined == other._joined)
        {
            return HasSameSigns(other) ? 0 : 1;
        }

        // the third price never takes the column of the second one
        if (!Counting().SequenceEqual(other.Counting()))
        {
            return null;
        }

        var (small, big) = _words.Length <= other._words.Length ? (this, other) : (other, this);
        var common = small._words.Where(big._words.Contains).ToList();
        if (common.Exists(word => word.Length > 1 && !IsNumber(word)))
        {
            var (less, more) = (small._words.Except(common).ToList(), big._words.Except(common).ToList());

            // "Preis EUR" and "Preis netto" are both a price with a word that changes nothing
            if (less.TrueForAll(word => Harmless.Contains(word)) && !(less.Count > 0 && common.TrueForAll(Harmless.Contains)))
            {
                var isTurned = common.Exists(Ordering.Contains) && !big._words.Where(common.Contains).SequenceEqual(common);
                return !isTurned && more.TrueForAll(word => big.IsHarmless(word, small)) ? 10 + less.Count + more.Count : null;
            }
        }

        var typos = small._words.Zip(big._words).Where(pair => pair.First != pair.Second).ToList();
        return small._words.Length == big._words.Length && typos.TrueForAll(pair => IsTypo(pair.First, pair.Second)) ? 100 + typos.Count : null;
    }

    /// <summary>The word is only in the longer one of two names and does not make it another one.</summary>
    private bool IsHarmless(string word, ColumnName shorter)
    {
        if (Units.Contains(word))
        {
            var isPrice = _isShortPrice || Holds("preis") || Holds("price") || Holds("kosten");
            return !isPrice && (word is "g" or "kg" || !(Holds("gewicht") || Holds("weight")));
        }

        var at = Array.IndexOf(_words, word);
        return Harmless.Contains(word)
            || (Article.Contains(word) && (at == 0 || shorter.IsCode || !Makers.Contains(_words[at - 1])))

            // a unit price is a price, a price unit is none
            || (word == "unit" && at + 1 < _words.Length && _words[at + 1] is "price" or "preis")
            || (word == "preis" && _isShortPrice)
            || (shorter._isGtin && word is NumberWord or "code" or "13" or "ean" or "gtin");

        bool Holds(string part) => Array.Exists(_words, one => one.Contains(part, StringComparison.Ordinal));
    }

    /// <summary>The numbers that tell two columns apart. EAN 13 is only the length of the EAN.</summary>
    private IEnumerable<string> Counting() => _words.Where(word => IsNumber(word) && !(_isGtin && word == "13"));

    private static bool IsNet(string word) => word is "netto" or "net";

    private static bool IsNumber(string word) => char.IsDigit(word[0]);

    private static char? SignOf(string word) => word switch
    {
        "eur" or "euro" => '€',
        "usd" => '$',
        "gbp" => '£',
        "prozent" or "percent" => '%',
        _ => null,
    };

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
                '#' => " nr ",
                _ => c.ToString(),
            });
        }

        // é loses its accent
        return string.Concat(text.ToString().Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
    }

    /// <summary>A letter too many or too few, two that changed places, or a wrong one in a long word.</summary>
    private static bool IsTypo(string a, string b)
    {
        var (small, big) = a.Length <= b.Length ? (a, b) : (b, a);
        var start = small.AsSpan().CommonPrefixLength(big);
        var end = 0;
        while (end < small.Length - start && small[^(end + 1)] == big[^(end + 1)])
        {
            end++;
        }

        var (rest, more) = (small.Length - start - end, big.Length - small.Length);
        return small.Length >= LettersForTypo && (rest, more) switch
        {
            (0, 1) => true,
            (1, 0) => small.Length >= LettersForWrongLetter,
            (2, 0) => small[start] == big[start + 1] && small[start + 1] == big[start],
            _ => false,
        };
    }

    // not (g), (m) and (l), those are units: Gewicht (g)
    [GeneratedRegex(@"\b(((?![gml])\p{L})\p{L}+)\s*\(\2\)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Initial();
}
