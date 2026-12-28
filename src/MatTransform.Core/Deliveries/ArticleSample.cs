using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Serialization;

namespace MatTransform.Core.Deliveries;

/// <summary>
/// Articles from everywhere in a list, to compare the next one with. Which ones they are depends on their number alone and not on where they stand, so every list of a supplier has the same.
/// </summary>
/// <param name="Key">The ids of the fields that tell the articles apart; none when nothing does.</param>
/// <param name="Telling">The ids of the other fields that are different in nearly every article: a name, an EAN.</param>
/// <param name="Fields">The ids of the fields that are kept of each article.</param>
/// <param name="Rows">What names the article, and then what stands in each field: of a price the number and its unit, of everything else only a fingerprint. Several rows with one number follow each other.</param>
/// <param name="IsWhole">The list has no other articles.</param>
public sealed record ArticleSample(IReadOnlyList<string> Key, IReadOnlyList<string> Telling, IReadOnlyList<string> Fields, IReadOnlyList<IReadOnlyList<string?>> Rows, bool IsWhole)
{
    /// <summary>Enough to notice something that is wrong with one article in a hundred.</summary>
    public const int Most = 1_000;

    public static ArticleSample None { get; } = new([], [], [], [], true);

    /// <summary>Articles whose number stands in more than one row.</summary>
    [JsonIgnore]
    public int Repeated => Rows.CountBy(row => row[0]!).Count(one => one.Value > 1);

    /// <summary>The different numbers.</summary>
    [JsonIgnore]
    public int Articles => Rows.Select(row => row[0]).Distinct(StringComparer.Ordinal).Count();

    /// <summary>Where a row keeps the field; nothing when it does not.</summary>
    public int? PlaceOf(string field) => Fields.Index().Where(one => one.Item == field).Select(one => (int?)(one.Index + 1)).FirstOrDefault();

    /// <summary>How many different values the field has.</summary>
    public int Different(string field) => PlaceOf(field) is { } place ? Rows.Select(row => row[place]).OfType<string>().Distinct(StringComparer.Ordinal).Count() : 0;

    /// <summary>The price that a row keeps, and what stood beside it. Nothing when there is none.</summary>
    internal static (decimal Price, string Unit)? PriceOf(string? kept) =>
        kept?.Split(' ', 2) is { } parts && decimal.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var price) && price > 0 ? (price, parts.Length > 1 ? parts[1] : "") : null;
}

/// <summary>A number for a text that is the same on every computer and in every version.</summary>
internal static class StableHash
{
    /// <summary>FNV-1a, and then stirred once more: without it numbers that follow each other would lie side by side.</summary>
    public static ulong Of(string text)
    {
        var hash = 14695981039346656037UL;
        foreach (var part in text)
        {
            hash = (((hash ^ (byte)part) * 1099511628211UL) ^ (byte)(part >> 8)) * 1099511628211UL;
        }

        hash = (hash ^ (hash >> 33)) * 0xff51afd7ed558ccdUL;
        hash = (hash ^ (hash >> 33)) * 0xc4ceb9fe1a85ec53UL;
        return hash ^ (hash >> 33);
    }

    /// <summary>Eight characters. Two different values have the same one in one of 281 trillion cases.</summary>
    public static string Short(string text)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, Of(text));
        return Convert.ToBase64String(bytes[..6]);
    }
}
