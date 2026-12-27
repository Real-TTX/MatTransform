using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>A draft with its open file and all rows that are here without reading it.</summary>
internal sealed class BenchSource(BenchDraft draft, PreparedRun prepared, OpenFile file, BenchCount count)
{
    private const int MostSamples = 5;

    private readonly Lazy<Tally> _first = new(() => file.Look(table => Tallying.Run(table, prepared.Input, file.Start)));

    public BenchDraft Draft { get; } = draft;

    public RunInput Input { get; } = prepared.Input;

    public FieldList Fields { get; } = prepared.Target.Fields;

    public WordList Words { get; } = prepared.Target.Words;

    public BenchCount Count { get; } = count;

    /// <summary>The numbers of all rows, or as long as nobody has counted them those of the first rows.</summary>
    public Tally Known => Count.Tally ?? _first.Value;

    /// <summary>Names how cells are filled by the rules as they are now, see <see cref="KeptRows"/>.</summary>
    private readonly string? _fill = prepared.Input.FillHash();

    /// <summary>The numbers belong to the rules as they are now. Otherwise nobody knows which rule is meant.</summary>
    public bool KnowsRules { get; } = count.IsExact || count.Tally is null;

    /// <summary>What was found, without what does not matter for the files that are made.</summary>
    public IReadOnlyList<CountedFinding> Findings => field ??= Input.Relevant(Known.Findings.Where(finding => finding.Rule is null || KnowsRules));

    public IEnumerable<CountedFinding> FindingsOf(string field) => Findings.Where(finding => finding.Stage == Stage.Field && finding.Field == field);

    public T Look<T>(Func<SourceTable, T> look) => file.Look(look);

    /// <summary>The row as the rules for rows leave it, when it is there.</summary>
    public SourceRow? Find(int number) => file.Kept.Find(number, _fill) ?? file.Start.FirstOrDefault(row => row.Number == number);

    /// <summary>The row as it stands in the file, when it is there.</summary>
    public SourceRow? Original(int number) => file.Start.FirstOrDefault(row => row.Number == number) ?? file.Kept.Find(number);

    /// <summary>The first rows as they stand in the file.</summary>
    public IReadOnlyList<SourceRow> Start => file.Start;

    /// <summary>All columns with some of their values. A heading between the articles fills a single cell and is an example for nothing, so such rows count only when a column has no other.</summary>
    public IReadOnlyList<BenchColumn> Columns()
    {
        var rows = file.Start.Where(row => row.Cells.Count(cell => !cell.IsBlank) > 1).ToList();
        return file.Look(table => table.Columns.Select((column, place) =>
        {
            var seen = rows.Select(row => row.Cells[place]).Where(cell => !cell.IsBlank).DistinctBy(cell => cell.AsText());
            return new BenchColumn(column.Name, [.. seen.Concat(column.SampleValues).DistinctBy(value => value.AsText()).Take(MostSamples).Select(value => FoundSample.Of(value, table.Kind))]);
        }).ToList());
    }

    /// <summary>The first rows and these.</summary>
    public IReadOnlyList<SourceRow> With(IEnumerable<int> others) =>
        [.. file.Start.Concat(others.Select(number => file.Kept.Find(number, _fill)).OfType<SourceRow>()).DistinctBy(row => row.Number).OrderBy(row => row.Number)];

    /// <summary>What becomes of the first rows and of these, without those that a rule leaves out.</summary>
    public IReadOnlyDictionary<int, ResultRow> Run(Transformation run, IEnumerable<int> others) => RunAll(run, others).Where(one => one.Left is null).ToDictionary(one => one.Row.Number, one => one.Row);

    /// <summary>
    /// The same with the rows that are left out, and the rule. A rule that compares rows knows only these few here, so what the count of all rows says about them is better.
    /// </summary>
    public IReadOnlyList<RowOnItsWay> RunAll(Transformation run, IEnumerable<int> others)
    {
        var left = new List<RowOnItsWay>();
        var stay = run.Rows(With(others), new RunReport { LeftOut = (row, rule) => left.Add(new RowOnItsWay(row, rule)) }).Select(row => new RowOnItsWay(row, null)).ToList();
        return [.. stay.Concat(left).Select(one => Count is { IsExact: true, Tally: { } all } ? one with { Left = all.Left.GetValueOrDefault(one.Row.Number) ?? (IsFirst(one.Row.Number) ? null : one.Left) } : one).OrderBy(one => one.Row.Number)];
    }

    /// <summary>The first look has seen the row, and it is known whether it stays.</summary>
    private bool IsFirst(int number) => file.Start.Count > 0 && number <= file.Start[^1].Number;

    /// <summary>The fields in the order of the page, group by group.</summary>
    public IReadOnlyList<FieldRow> InOrder => InOrderOf(Fields);

    public static IReadOnlyList<FieldRow> InOrderOf(FieldList fields) => [.. fields.Rows.OrderBy(row => row.Group)];

    public string? ColumnOf(string field) => ProfileEdit.ColumnOf(Input.Profile, field);
}

/// <summary>A row and what has become of it.</summary>
/// <param name="Row">When a rule for the rows of the file has left it out, its fields have no values.</param>
/// <param name="Left">The rule that has left it out.</param>
internal sealed record RowOnItsWay(ResultRow Row, RulePlace? Left);
