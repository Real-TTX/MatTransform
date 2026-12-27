using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

/// <summary>A few rows of a file go through the same rules as the whole file, and whoever listens hears which rule hit which row.</summary>
public sealed class PartOfAFileTests
{
    private const string List = "Nr;Gruppe;Preis\nA1;Ordner;5,00\nA2;;12,50\nA1;;6,00\nA3;Locher;7,00\nA2;;auf Anfrage\nA1;;8,00";

    private static readonly TargetField[] Fields = [Make.Field("Nr", required: true), Make.Field("Gruppe"), Make.Field("Preis", FieldType.Money)];

    public static TheoryData<string> Rules => ["first", "last", "last of the finished rows", "both", "filled"];

    [Theory]
    [MemberData(nameof(Rules))]
    public void The_rows_of_the_file_give_the_same_as_the_file(string rules)
    {
        using var table = Make.Csv(List);
        var (run, twin) = (Run(table, rules), Run(table, rules));
        var rows = table.Rows().ToList();
        var (whole, part) = (new RunReport(), new RunReport());
        Assert.Equal(Text(run.Rows(whole)), Text(twin.Rows(rows, part)));
        Assert.Equal(Text(whole), Text(part));

        // the second time, when the file is known, and with rows that are read from it while they run
        Assert.Equal(Text(run.Rows()), Text(run.Rows(table.Rows())));
    }

    [Theory]
    [MemberData(nameof(Rules))]
    public void The_file_and_a_part_of_it_run_in_turns(string rules)
    {
        using var table = Make.Csv(List);
        var run = Run(table, rules);
        var rows = table.Rows().ToList();
        var part = rows.Where(row => row.Number is 3 or 4 or 6).ToList();
        var (all, some) = (Text(Run(table, rules).Rows()), Text(Run(table, rules).Rows(part)));

        var (whole, few, again) = (new List<ResultRow>(), new List<ResultRow>(), new List<ResultRow>());
        using var first = run.Rows().GetEnumerator();
        using var second = run.Rows(part).GetEnumerator();
        using var third = run.Rows(rows).GetEnumerator();
        for (var more = true; more;)
        {
            more = Step(first, whole) | Step(second, few) | Step(third, again);
        }

        Assert.Equal((all, some, all), (Text(whole), Text(few), Text(again)));

        static bool Step(IEnumerator<ResultRow> from, List<ResultRow> to)
        {
            if (!from.MoveNext())
            {
                return false;
            }

            to.Add(from.Current);
            return true;
        }
    }

    [Fact]
    public void Only_the_rows_of_the_part_are_compared()
    {
        using var table = Make.Csv(List);
        var run = Run(table, "last");
        Assert.Equal(["A1", "A2"], run.Rows(table.Rows().Take(3)).Select(row => row.Values[0].AsText()).Order());
        Assert.Equal([7], run.Rows().Where(row => row.Values[0].AsText() == "A1").Select(row => row.Number));
    }

    [Fact]
    public void Every_hit_of_a_rule_is_heard()
    {
        using var table = Make.Csv(List);
        var profile = new Profile
        {
            RowRules = [new DropWhen(new Condition("Nr", Comparison.Is, "A3")), new FillFromAbove("Gruppe")],
            ResultRules = [new DropRepeated("Nr", Occurrence.First), new ReportWhen(new Condition("Preis", Comparison.IsGreater, "10"))],
        };
        var run = Make.Run(table, profile with { Fields = [.. Fields.Select(field => new FieldMapping(field.Id, field.Id))] }, null, Fields);
        var heard = new List<(int, Stage, int)>();
        var report = new RunReport { RuleHit = (row, stage, rule) => heard.Add((row, stage, rule)) };
        for (var i = 0; i < 2; i++)
        {
            heard.Clear();
            _ = run.Rows(report).Count();
            Assert.Equal(
                [(3, Stage.Rows, 1), (3, Stage.Result, 1), (4, Stage.Rows, 1), (4, Stage.Result, 0), (5, Stage.Rows, 0), (6, Stage.Rows, 1), (7, Stage.Rows, 1), (7, Stage.Result, 0)],
                heard);
            Assert.All(heard.GroupBy(hit => (hit.Item2, hit.Item3)), hits => Assert.Equal(hits.Count(), report.HitsOf(hits.Key.Item1, hits.Key.Item2)));
        }
    }

    [Fact]
    public void Every_row_that_is_left_out_is_shown_as_it_was()
    {
        using var table = Make.Csv(List);
        var profile = new Profile
        {
            Fields = [.. Fields.Select(field => new FieldMapping(field.Id, field.Id))],
            RowRules = [new FillFromAbove("Gruppe"), new DropWhen(new Condition("Nr", Comparison.Is, "A3"))],
            ResultRules = [new DropRepeated("Nr", Occurrence.Last)],
        };
        var left = new List<string>();
        var report = new RunReport { LeftOut = (row, rule) => left.Add($"{row.Number} {rule.Stage} {rule.Rule} {row.Source.Cells[1].AsText()} {string.Join('|', row.Values.Select(value => value.AsText()))}") };
        var stay = Make.Run(table, profile, null, Fields).Rows(report).Select(row => row.Number).ToList();
        Assert.Equal(["2 Result 0 Ordner A1|Ordner|5", "4 Result 0 Ordner A1|Ordner|6", "5 Rows 1 Locher "], left);
        Assert.Equal([3, 6, 7], stay);
        Assert.Equal(left.Count, report.Dropped);
    }

    private static Transformation Run(SourceTable table, string rules)
    {
        RowRule[] rows = rules switch
        {
            "first" => [new DropRepeated("Nr", Occurrence.First)],
            "last" => [new DropRepeated("Nr", Occurrence.Last)],
            "both" => [new DropRepeated("Gruppe", Occurrence.Last)],
            "filled" => [new FillFromAbove("Gruppe")],
            _ => [],
        };
        RowRule[] results = rules is "last of the finished rows" or "both" ? [new DropRepeated("Nr", Occurrence.Last)] : [];
        var profile = new Profile { Fields = [.. Fields.Select(field => new FieldMapping(field.Id, field.Id))], RowRules = rows, ResultRules = results };
        return new Transformation(table, Fields, profile);
    }

    private static string Text(IEnumerable<ResultRow> rows) =>
        string.Join('\n', rows.Select(row => $"{row.Number}|{string.Join('|', row.Values.Select(value => value.AsText()))}|{string.Join(',', row.Problems.Select(problem => problem.Problem.Code))}"));

    private static string Text(RunReport report) => $"{report.Read} {report.Dropped} {report.HeldBack} {report.HitsOf(Stage.Rows, 0)} {report.HitsOf(Stage.Result, 0)} "
        + string.Join(',', report.Findings.Select(finding => $"{finding.Code}{finding.Rows}{string.Join('+', finding.FirstRows)}"));
}
