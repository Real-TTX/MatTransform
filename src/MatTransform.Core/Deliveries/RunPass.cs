using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Deliveries;

/// <summary>Goes over all rows of a list, once for every file that comes out of it. The first time it also counts, keeps the first articles and writes down what stays out.</summary>
public sealed class RunPass
{
    private readonly SourceTable _table;
    private readonly RunInput _input;
    private readonly Action<int> _progress;
    private readonly Transformation _run;
    private readonly FindingValues _values = new();
    private readonly GoodRows _good;
    private readonly RuleHits _hits;
    private readonly List<ResultRow> _first = [];
    private readonly List<HeldRow> _held = [];
    private readonly List<HeldRow> _left = [];
    private readonly FieldLevels _levels;
    private readonly SameArticles _same;
    private readonly ArticleSampler _articles;

    /// <summary>The place of the column that each field comes from, or minus one.</summary>
    private readonly int[] _columns;

    /// <summary>The row that is being calculated, as it stands in the file: a rule may have changed the one in the result.</summary>
    private SourceRow? _original;

    /// <summary>How often the rows go by for this file, and how often they have done so. What the first file has learned the others know.</summary>
    private int _rounds;
    private int _round;

    /// <param name="progress">Hears the number of rows that are done for this file.</param>
    /// <param name="last">Articles of the last list of this supplier, to look for them in this one.</param>
    public RunPass(SourceTable table, RunInput input, Action<int> progress, ArticleSample? last = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        (_table, _input, _progress) = (table, input, progress);
        (_run, _good, _hits, _rounds) = (input.On(table), new GoodRows(input.Fields), new RuleHits(Report) { OnLeftOut = Leave }, input.Rounds());
        last ??= ArticleSample.None;
        _columns = [.. input.Fields.Select(field => ProfileEdit.ColumnOf(input.Profile, field.Id) is { } column ? table.IndexOf(column) : -1)];
        (_levels, _same) = (new FieldLevels(input.Fields), new SameArticles(input.Fields, last, UnitOf));
        _articles = new ArticleSampler(input.Fields, [.. input.Fields.Index().Where(field => input.Carries(field.Item.Id)).Select(field => field.Index)], SameArticles.PlacesOf(input.Fields, last.Key), UnitOf);
    }

    public RunReport Report { get; } = new();

    public IReadOnlyList<string> MissingColumns => [.. _run.MissingColumns];

    public IReadOnlyList<string> MissingRules => [.. _run.MissingRules];

    /// <summary>The columns of the file.</summary>
    public IReadOnlyList<string> Columns => [.. _table.Columns.Select(column => column.Name)];

    public IReadOnlyList<TargetField> Fields => _input.Fields;

    public int DamagedCharacters => _table.DamagedCharacters;

    /// <summary>Signs that one of the files cannot hold.</summary>
    public string Replaced => _input.Replaced(_good.Signs);

    /// <summary>The other sheets or lists of the file.</summary>
    public OtherLists? Others(ProfileContent content) => OtherLists.Of(_table, content);

    /// <summary>Counts all rows without writing a file that goes out.</summary>
    /// <param name="heldBack">Asked for the table of the rows that stay out as soon as there is one; nothing when nobody wants it.</param>
    public void Count(Func<HeldBackCsv>? heldBack = null)
    {
        foreach (var _ in FirstTime(heldBack))
        {
        }
    }

    /// <summary>Counts all rows and writes the first file.</summary>
    /// <param name="heldBack">Asked for the table of the rows that stay out as soon as there is one.</param>
    public WriteResult CountAndWrite(RunOutput output, Stream target, Func<HeldBackCsv> heldBack)
    {
        ArgumentNullException.ThrowIfNull(output);
        return Checked(OutputWriter.Write(target, output.Output, _input.Fields, FirstTime(heldBack)));
    }

    /// <summary>Writes one more file.</summary>
    /// <exception cref="InvalidOperationException">It has another number of articles than the first one.</exception>
    public WriteResult Write(RunOutput output, Stream target)
    {
        ArgumentNullException.ThrowIfNull(output);
        return Checked(OutputWriter.Write(target, output.Output, _input.Fields, _run.Rows(Originals(), areAll: true)));
    }

    /// <summary>Writes the numbers down.</summary>
    public void Fill(DeliveryRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        (run.Read, run.Good, run.HeldBack, run.Dropped) = (Report.Read, Report.Good, Report.HeldBack, Report.Dropped);
        run.Findings = _input.Relevant([.. _values.Of(Report), .. _good.WithoutPrice.Where(finding => !HasLostItsColumn(finding.Field!))]);
        run.Rules = _hits.Result(_input.Profile);
        run.Sample = ResultSample.Of(_input.Fields, _first);
        run.Held = HeldRows.Of(Columns, _held, _left);
        run.Levels = _levels.Result;
        run.Articles = _articles.Result();
        run.Prices = _articles.Prices;
    }

    /// <summary>What is different from the last list of the supplier. Only after <see cref="Fill"/>, and for a pass that was told its articles.</summary>
    /// <param name="last">Nothing when there is none: then only what is strange in the list itself.</param>
    public IReadOnlyList<CheckReason> Compare(DeliveryRun? last, DeliveryRun run, string basis, string supplier, DateOnly today) => last is null ? [.. RunCompare.Alone(null, run, today)] : RunCompare.With(last, run, _same, basis, supplier, today);

    private string UnitOf(ResultRow row, int field) => _columns[field] is var column and >= 0 ? PriceUnit.Of(row.Source.Cells[column]) : "";

    private void Leave(ResultRow row, RulePlace by, bool isFirst)
    {
        if (_left.Count < HeldRows.Most)
        {
            _left.Add(HeldRow.Of(_original!, by));
        }
    }

    /// <summary>Then its column is what somebody has to hear of, and not that each article lacks a price.</summary>
    private bool HasLostItsColumn(string field) => ProfileEdit.ColumnOf(_input.Profile, field) is { } column && _run.MissingColumns.Contains(column, StringComparer.OrdinalIgnoreCase);

    private IEnumerable<ResultRow> FirstTime(Func<HeldBackCsv>? heldBack)
    {
        var stayOut = (HeldBackCsv?)null;
        foreach (var row in _run.Rows(Originals(), Report, areAll: true))
        {
            foreach (var problem in row.Problems)
            {
                _values.Add(problem, _original!);
            }

            _same.Add(row);
            if (!row.HeldBack)
            {
                _good.Add(row);
                _levels.Add(row);
                _articles.Add(row);
                if (_first.Count < ResultSample.Most)
                {
                    _first.Add(row);
                }
            }
            else
            {
                if (_held.Count < HeldRows.Most)
                {
                    _held.Add(HeldRow.Of(_original!, row));
                }

                if (heldBack is not null)
                {
                    (stayOut ??= heldBack()).Add(_original!, row);
                }
            }

            yield return row;
        }
    }

    private IEnumerable<SourceRow> Originals()
    {
        var done = 0;
        foreach (var row in _table.Rows())
        {
            _original = row;
            _progress(((_round * _table.RowCount) + ++done) / _rounds);
            yield return row;
        }

        (_round, _rounds) = _round + 1 < _rounds ? (_round + 1, _rounds) : (0, 1);
    }

    /// <summary>A file with fewer articles than were counted must never go out.</summary>
    private WriteResult Checked(WriteResult written) =>
        written.Rows == Report.Good ? written : throw new InvalidOperationException($"The file has {written.Rows} articles, but {Report.Good} were counted.");
}
