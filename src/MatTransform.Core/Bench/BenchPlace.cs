using System.Globalization;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Running;

namespace MatTransform.Core.Bench;

/// <summary>The parts of the workbench, in the order in which a list goes through them.</summary>
public enum BenchStation
{
    Reading,

    /// <summary>The rules for the rows of the file.</summary>
    Rows,
    Fields,

    /// <summary>The rules for the finished rows.</summary>
    Result,

    /// <summary>What goes out, and saving the profile.</summary>
    Output,
}

/// <summary>What somebody looks at in the workbench. It stands in the address, so going back and links work.</summary>
/// <param name="Field">The key of the field, or <see cref="ProfileEdit.All"/>.</param>
/// <param name="Row">The row whose value is explained, or the one that stands on top.</param>
/// <param name="Shape">What is looked at alone: a spelling of the field, see <see cref="Spelling.IdOf"/>, or one of <see cref="RowShow"/> at the rules.</param>
/// <param name="IsWide">All columns are shown beside the rules, and not only the first.</param>
public sealed record BenchPlace(BenchStation Station, string? Field = null, int? Row = null, string? Shape = null, bool IsWide = false)
{
    public static BenchPlace Of(string? station, string? field, int? row, string? shape, bool isWide = false) =>
        !Enum.TryParse<BenchStation>(station, ignoreCase: true, out var known) || !Enum.IsDefined(known) || known == BenchStation.Fields ? new(BenchStation.Fields, field, row, shape)
        : known is BenchStation.Rows or BenchStation.Result ? new BenchPlace(known, Row: row, IsWide: isWide).With(Enum.TryParse<RowShow>(shape, ignoreCase: true, out var show) && Enum.IsDefined(show) ? show : RowShow.All)
        : new(known);

    /// <summary>Which rows are shown beside the rules.</summary>
    public RowShow Show => Enum.TryParse<RowShow>(Shape, ignoreCase: true, out var show) ? show : RowShow.All;

    /// <summary>The same place with these rows.</summary>
    public BenchPlace With(RowShow show) => this with { Shape = show == RowShow.All ? null : show.ToString().ToLowerInvariant() };

    /// <summary>The place with the rules of this stage.</summary>
    public static BenchPlace Of(Stage stage, int? row = null) => new(stage == Stage.Rows ? BenchStation.Rows : BenchStation.Result, Row: row);

    /// <summary>Which rules for rows are worked on here; nothing at the other stations.</summary>
    public RuleStage? Rules => Station switch
    {
        BenchStation.Rows => RuleStage.Rows,
        BenchStation.Result => RuleStage.Result,
        _ => null,
    };

    /// <summary>The address behind the number of the draft.</summary>
    public string Address
    {
        get
        {
            var query = new[] { Row is { } row ? "row=" + row.ToString(CultureInfo.InvariantCulture) : null, Shape is { } shape ? "shape=" + Uri.EscapeDataString(shape) : null, IsWide ? "wide=true" : null }.OfType<string>().ToList();
            return $"/{Station.ToString().ToLowerInvariant()}{(Field is null ? "" : "/" + Uri.EscapeDataString(Field))}{(query.Count == 0 ? "" : "?" + string.Join('&', query))}";
        }
    }
}
