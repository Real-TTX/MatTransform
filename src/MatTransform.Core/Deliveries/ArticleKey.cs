using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>Finds out by which fields the articles of a list are told apart: by one of them, or by a number and a size when one number stands for several sizes.</summary>
internal static class ArticleKey
{
    /// <summary>So many of a hundred articles have to be the only one with their value.</summary>
    private const int Almost = 90;

    /// <summary>A stock is different in nearly every article too, and only a number is different in all of them.</summary>
    private const int All = 98;

    /// <summary>What has told the articles apart once is kept until it hardly does so any more.</summary>
    private const int Still = 10;
    private const int MostFields = 3;
    private const int LongestText = 200;

    /// <param name="rows">The first rows of the list.</param>
    /// <param name="last">What told the articles of the last list apart. It stays as long as it does so here.</param>
    /// <returns>The places of the fields; none when the articles cannot be told apart.</returns>
    public static IReadOnlyList<int> Choose(IReadOnlyList<TargetField> fields, IReadOnlyList<ResultRow> rows, IReadOnlyList<int> last)
    {
        if (last.Count > 0 && IsFilled(rows, last) && IsMostly(rows, last, Still)) // every row may be there twice, and that is only seen with the same key
        {
            return last;
        }

        var telling = Telling(fields, rows);
        if (telling.Where(field => IsMostly(rows, [field], Almost)).Select(field => (int?)field).FirstOrDefault() is { } one)
        {
            return [one];
        }

        if (telling.Count > 0 && Several(rows, telling) is var several && IsHalf(rows, several))
        {
            return several;
        }

        return Filled(fields, rows).Where(field => fields[field].Type == FieldType.WholeNumber && IsMostly(rows, [field], All)).Take(1).ToList();
    }

    /// <summary>What names an article, the same for the same one: without blanks around it, and small letters are as good as large ones. Nothing for an article without a number.</summary>
    public static string? Of(ResultRow row, IReadOnlyList<int> key) =>
        row.Values[key[0]].IsBlank ? null : key.Count == 1 ? Text(row.Values[key[0]]) : string.Join('\n', key.Select(place => Text(row.Values[place])));

    public static string Text(Value value)
    {
        var text = value.AsText().Trim();
        return CleanText.Of(text.Length <= LongestText ? text : text[..LongestText]).ToUpperInvariant();
    }

    /// <summary>The number and what follows it in the target, until nearly every article is the only one of its kind.</summary>
    private static IReadOnlyList<int> Several(IReadOnlyList<ResultRow> rows, IReadOnlyList<int> telling)
    {
        List<int> key = [telling[0]];
        while (key.Count < MostFields && !IsMostly(rows, key, Almost))
        {
            var others = telling.Except(key).Select(field => (Field: field, Different: Different(rows, [.. key, field]))).ToList();
            var next = others.Where(one => IsMostly(rows, [.. key, one.Field], Almost)).Concat(others.OrderByDescending(one => one.Different)).FirstOrDefault((Field: -1, Different: 0));
            if (next.Different <= Different(rows, key))
            {
                break;
            }

            key.Add(next.Field);
        }

        return key;
    }

    /// <summary>The fields that may be asked, the best first: a required one, then a full one, then an EAN. A whole number is only one of them when the target wants it: most others change every day.</summary>
    private static IReadOnlyList<int> Telling(IReadOnlyList<TargetField> fields, IReadOnlyList<ResultRow> rows) =>
        [.. Filled(fields, rows).Where(field => fields[field].Type is FieldType.Text or FieldType.Gtin || fields[field] is { Type: FieldType.WholeNumber, Required: true }).Where(field => Different(rows, [field]) > 1 || rows.Count == 1)
            .OrderByDescending(field => fields[field].Required).ThenByDescending(field => rows.Count(row => !row.Values[field].IsBlank) * 100L >= rows.Count * (long)Almost)
            .ThenByDescending(field => fields[field] is { Type: FieldType.Gtin, Required: false })];

    private static IEnumerable<int> Filled(IReadOnlyList<TargetField> fields, IReadOnlyList<ResultRow> rows) =>
        Enumerable.Range(0, fields.Count).Where(field => rows.Count(row => !row.Values[field].IsBlank) is var filled && filled > 0 && filled * 2 >= rows.Count);

    private static int Different(IReadOnlyList<ResultRow> rows, IReadOnlyList<int> key) => rows.Select(row => Of(row, key)).OfType<string>().Distinct(StringComparer.Ordinal).Count();

    private static bool IsMostly(IReadOnlyList<ResultRow> rows, IReadOnlyList<int> key, int percent) => Different(rows, key) * 100L >= rows.Count(row => !row.Values[key[0]].IsBlank) * (long)percent;

    private static bool IsHalf(IReadOnlyList<ResultRow> rows, IReadOnlyList<int> key) =>
        IsFilled(rows, key) && Different(rows, key) * 2 >= rows.Count(row => !row.Values[key[0]].IsBlank);

    private static bool IsFilled(IReadOnlyList<ResultRow> rows, IReadOnlyList<int> key) => rows.Count(row => !row.Values[key[0]].IsBlank) is var filled && filled > 0 && filled * 2 >= rows.Count;
}
