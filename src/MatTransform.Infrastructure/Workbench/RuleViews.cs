using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>Draws the rules for whole rows with what each of them does, and beside them rows that show it: those that a rule hits on top, then the first ones of the file.</summary>
internal static class RuleViews
{
    private const int MostRows = 40;
    private const int MostOfARule = 6;
    private const int MostColumns = 60;

    public static RulesPart Draw(BenchSource source, RuleStage stage, int? first)
    {
        var (input, place) = (source.Input, stage.ForEngine());
        var run = source.Look(input.On);
        var hits = source.KnowsRules ? source.Known.Rules.Where(rule => rule.Stage == place).SelectMany(rule => rule.FirstRows.Take(MostOfARule)).ToHashSet() : [];
        var wrong = stage == RuleStage.Result ? source.Findings.Where(finding => finding.Blocks).SelectMany(finding => finding.FirstRows.Take(2)).ToHashSet() : [];
        var all = source.RunAll(run, first is { } asked ? [asked, .. hits, .. wrong] : [.. hits, .. wrong]);
        var there = stage == RuleStage.Rows ? all : all.Where(row => row.Left?.Stage != Stage.Rows);
        var rows = there.OrderByDescending(row => row.Row.Number == first).ThenByDescending(row => hits.Contains(row.Row.Number)).ThenByDescending(row => wrong.Contains(row.Row.Number)).ThenBy(row => row.Row.Number).Take(MostRows).ToList();
        var columns = stage == RuleStage.Rows ? ColumnsOf(source) : FieldsOf(source);
        var shown = columns.OrderByDescending(column => column.Column.IsNamed).Take(MostColumns).ToList();
        return new RulesPart(stage, Items(source, Lacks(source), stage), [.. shown.Select(column => column.Column)], columns.Count - shown.Count, [.. rows.Select(row => ToRow(source, stage, row, shown))]);
    }

    /// <summary>The rules that cannot run.</summary>
    public static IReadOnlyList<RuleLack> Lacks(BenchSource source) => RuleLack.Of(source.Input, source.Look(table => source.Input.On(table).MissingColumns));

    private static IReadOnlyList<RuleItem> Items(BenchSource source, IReadOnlyList<RuleLack> lacks, RuleStage stage)
    {
        var rules = RuleEdit.Of(source.Input.Profile, stage);
        return [.. rules.Zip(StepKeys.Of(rules)).Index().Select(one =>
        {
            var ((rule, key), at) = (one.Item, one.Index);
            var (meant, place) = (source.Input.Meant(rule), new RulePlace(stage.ForEngine(), at));
            var isCounted = source.Count.IsExact && !rule.Off && meant is { Off: false };
            return new RuleItem(rule, key, meant, isCounted ? source.Known.Of(place) ?? new RuleTally(place.Stage, at, 0, 0, []) : null, [.. lacks.Where(lack => lack.Place == place)],
                isCounted ? source.Known.Findings.Where(finding => finding.By() == place && finding.Code == ProblemCode.NotComparable).Sum(finding => finding.Rows) : 0);
        })];
    }

    private static List<(RuleColumn Column, int Place)> ColumnsOf(BenchSource source)
    {
        var named = NamedBy(source, RuleStage.Rows).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return source.Look(table => table.Columns.Select((column, place) => (new RuleColumn(column.Name, null, named.Contains(column.Name)), place)).ToList());
    }

    /// <summary>The fields that have a value from somewhere, and those that a rule speaks of.</summary>
    private static List<(RuleColumn Column, int Place)> FieldsOf(BenchSource source)
    {
        var named = NamedBy(source, RuleStage.Result).ToHashSet(StringComparer.Ordinal);
        var places = source.Input.Fields.Index().ToDictionary(field => field.Item.Id, field => field.Index);
        return [.. source.InOrder.Select(row => row.Field).Where(field => named.Contains(field.Id) || field.Required || ProfileEdit.IsFilled(ProfileEdit.Of(source.Draft.Content, field.Id)))
            .Select(field => (new RuleColumn(field.Name, field, named.Contains(field.Id)), places[field.Id]))];
    }

    private static IEnumerable<string> NamedBy(BenchSource source, RuleStage stage) => source.Input.ActiveRules().Where(one => one.Place.Stage == stage.ForEngine()).SelectMany(one => one.Rule.Names());

    private static RuleRow ToRow(BenchSource source, RuleStage stage, RowOnItsWay row, IReadOnlyList<(RuleColumn Column, int Place)> columns)
    {
        var (number, place) = (row.Row.Number, stage.ForEngine());
        var before = stage == RuleStage.Rows ? source.Original(number) : null;
        var reported = row.Row.Problems.Where(problem => problem is { Problem.Code: ProblemCode.Reported, Rule: not null } && problem.Stage == place).Select(problem => problem.Rule!.Value).Distinct();
        return new RuleRow(number, row.Left?.Stage == place ? row.Left : null, [.. reported], [.. columns.Select(column => Cell(column.Column, column.Place))]);

        RuleCell Cell(RuleColumn column, int at)
        {
            if (column.Field is { } field)
            {
                return new RuleCell(row.Row.Values[at], Problem: FieldViews.Of(row.Row, field.Id).FirstOrDefault());
            }

            var cell = row.Row.Source.Cells[at];
            return new RuleCell(cell, IsNew: before is not null && before.Cells[at].IsBlank && !cell.IsBlank);
        }
    }
}
