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

    /// <summary>What was found, without what does not matter for the files that are made.</summary>
    public IReadOnlyList<CountedFinding> Findings => field ??= Input.Relevant(Known.Findings);

    public IEnumerable<CountedFinding> FindingsOf(string field) => Findings.Where(finding => finding.Stage == Stage.Field && finding.Field == field);

    public T Look<T>(Func<SourceTable, T> look) => file.Look(look);

    public SourceRow? Find(int number) => file.Kept.Find(number) ?? file.Start.FirstOrDefault(row => row.Number == number);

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

    /// <summary>What becomes of the first rows and of these.</summary>
    public IReadOnlyDictionary<int, ResultRow> Run(Transformation run, IEnumerable<int> others)
    {
        var rows = file.Start.Concat(others.Select(file.Kept.Find).OfType<SourceRow>()).DistinctBy(row => row.Number).OrderBy(row => row.Number);
        return run.Rows(rows).ToDictionary(row => row.Number);
    }

    /// <summary>The fields in the order of the page, group by group.</summary>
    public IReadOnlyList<FieldRow> InOrder => InOrderOf(Fields);

    public static IReadOnlyList<FieldRow> InOrderOf(FieldList fields) => [.. fields.Rows.OrderBy(row => row.Group)];

    public string? ColumnOf(string field) => ProfileEdit.ColumnOf(Input.Profile, field);
}
