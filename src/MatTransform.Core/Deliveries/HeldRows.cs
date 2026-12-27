using MatTransform.Core.Documents;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Deliveries;

/// <summary>The first rows that stay out, for a page. All of them stand in the table, see <see cref="HeldBackCsv"/>.</summary>
/// <param name="Columns">The first columns of the file.</param>
public sealed record HeldRows(IReadOnlyList<string> Columns, IReadOnlyList<HeldRow> Rows)
{
    public const int Most = 100;
    public const int MostColumns = 100;

    public static HeldRows None { get; } = new([], []);

    public static HeldRows Of(IReadOnlyList<string> columns, IReadOnlyList<HeldRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Count == 0 ? None : new([.. columns.Take(MostColumns)], rows);
    }
}

/// <param name="Number">The number of the row in the list.</param>
/// <param name="Cells">As the file has them; nothing for an empty one.</param>
public sealed record HeldRow(int Number, IReadOnlyList<HeldReason> Reasons, IReadOnlyList<FoundSample?> Cells)
{
    private const int LongestText = 200;

    /// <param name="original">The row as the file has it.</param>
    /// <param name="result">What became of it.</param>
    internal static HeldRow Of(SourceRow original, ResultRow result) => new(
        original.Number,
        [.. HeldReason.Of(result).Select(reason => reason with { Problem = reason.Problem with { Found = reason.Problem.Found is { } found ? CleanText.Cut(found, LongestText) : null } })],
        [.. original.Cells.Take(HeldRows.MostColumns).Select(cell => cell.IsBlank ? null : new FoundSample(CleanText.Cut(cell.AsText(), LongestText), cell.Kind))]);
}

/// <summary>Why a row stays out.</summary>
/// <param name="Field">The id of the field; nothing when the row itself is wrong.</param>
/// <param name="Rule">The rule that has found it.</param>
public sealed record HeldReason(string? Field, Problem Problem, RulePlace? Rule = null)
{
    /// <summary>Only what holds the row back. A hint beside it is no reason.</summary>
    internal static IEnumerable<HeldReason> Of(ResultRow row) => row.Problems.Where(problem => problem.Problem.Blocks).Select(problem => new HeldReason(problem.FieldId, problem.Problem, problem.Rule is { } rule ? new RulePlace(problem.Stage, rule) : null)).Distinct();

    public string Text(string language, IReadOnlyDictionary<string, string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var text = EngineText.Of(language, Problem);
        return Field is not null && fields.TryGetValue(Field, out var field) ? $"{field}: {text}" : text;
    }
}
