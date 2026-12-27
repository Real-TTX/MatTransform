using System.Globalization;
using MatTransform.Core.Profiles;

namespace MatTransform.Core.Bench;

/// <summary>The parts of the workbench, in the order in which a list goes through them.</summary>
public enum BenchStation
{
    Reading,
    Fields,

    /// <summary>What goes out, and saving the profile.</summary>
    Output,
}

/// <summary>What somebody looks at in the workbench. It stands in the address, so going back and links work.</summary>
/// <param name="Field">The key of the field, or <see cref="ProfileEdit.All"/>.</param>
/// <param name="Row">The row whose value is explained.</param>
/// <param name="Shape">The spelling that is looked at alone, see <see cref="Spelling.IdOf"/>.</param>
public sealed record BenchPlace(BenchStation Station, string? Field = null, int? Row = null, string? Shape = null)
{
    public static BenchPlace Of(string? station, string? field, int? row, string? shape) =>
        Enum.TryParse<BenchStation>(station, ignoreCase: true, out var known) && known is BenchStation.Reading or BenchStation.Output ? new(known) : new(BenchStation.Fields, field, row, shape);

    /// <summary>The address behind the number of the draft.</summary>
    public string Address
    {
        get
        {
            var query = new[] { Row is { } row ? "row=" + row.ToString(CultureInfo.InvariantCulture) : null, Shape is { } shape ? "shape=" + Uri.EscapeDataString(shape) : null }.OfType<string>().ToList();
            return $"/{Station.ToString().ToLowerInvariant()}{(Field is null ? "" : "/" + Uri.EscapeDataString(Field))}{(query.Count == 0 ? "" : "?" + string.Join('&', query))}";
        }
    }
}
