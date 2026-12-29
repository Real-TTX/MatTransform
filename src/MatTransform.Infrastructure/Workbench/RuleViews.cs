using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>Draws the rules for whole rows with what each of them does, and beside them rows that show it, in the order of the file: the first ones, and some that a rule hits.</summary>
internal static class RuleViews
{
    private const int MostRows = 40;
    private const int MostOfARule = 6;
    private const int MostOfAFinding = 2;
    private const int MostColumns = 60;

    /// <summary>For somebody who wants to see them all. A list with more was read in a wrong way.</summary>
    private const int MostWideColumns = 500;

    public static RulesPart Draw(BenchSource source, RuleStage stage, BenchPlace place)
    {
        var counts = Counts(source, stage);
        var show = source.Count.IsExact && counts.All(one => one.Show != place.Show) ? RowShow.All : place.Show; // the last one of them is gone
        var columns = stage == RuleStage.Rows ? ColumnsOf(source) : FieldsOf(source);
        var first = FieldViews.Naming(source.Input).ToList();
        var shown = columns.OrderBy(column => column.Field is { } field && first.IndexOf(field) is var at and >= 0 ? at : column.Column.IsNamed ? first.Count : first.Count + 1).Take(place.IsWide ? MostWideColumns : MostColumns).ToList();
        var notes = new RowNotes(source.Input);
        return new RulesPart(stage, Items(source, Lacks(source), stage), show, counts, [.. shown.Select(column => column.Column)], columns.Count - shown.Count,
            [.. Rows(source, stage, show, show == RowShow.All ? place.Row : null, notes).Select(row => ToRow(source, stage, row, shown, notes))]) { IsWide = shown.Count > MostColumns };
    }

    private static IReadOnlyList<RowsOf> Counts(BenchSource source, RuleStage stage)
    {
        if (source.Count.Tally is not { } tally)
        {
            return [];
        }

        var left = tally.DroppedBy(Stage.Rows);
        var all = stage == RuleStage.Rows
            ? new[] { new RowsOf(RowShow.All, tally.Read), new RowsOf(RowShow.Left, left), new RowsOf(RowShow.Notes, tally.Reported) }
            : [new RowsOf(RowShow.All, tally.Read - left), new RowsOf(RowShow.Left, tally.Dropped - left), new RowsOf(RowShow.Notes, tally.Noted), new RowsOf(RowShow.Errors, tally.HeldBack)];
        return all.Skip(1).Any(one => one.Rows > 0) ? [.. all.Where(one => one.Show == RowShow.All || one.Rows > 0)] : [];
    }

    /// <param name="first">Somebody has asked for this row, so it stands on top.</param>
    private static List<RowOnItsWay> Rows(BenchSource source, RuleStage stage, RowShow show, int? first, RowNotes notes)
    {
        var place = stage.ForEngine();
        var hits = (source.KnowsRules ? source.Known.Rules.Where(rule => rule.Stage == place) : []).SelectMany(rule => show == RowShow.All ? rule.FirstRows.Take(MostOfARule) : rule.FirstRows);
        var found = source.Findings.Where(finding => stage == RuleStage.Result && finding.Blocks == show is not RowShow.Notes).SelectMany(finding => show == RowShow.All ? finding.FirstRows.Take(MostOfAFinding) : finding.FirstRows);
        var special = hits.Concat(found).Concat(first is { } asked ? [asked] : []).ToHashSet();
        return [.. source.RunAll(source.Look(source.Input.On), special)
            .Where(row => (stage == RuleStage.Rows || row.Left?.Stage != Stage.Rows) && IsShown(row))
            .OrderByDescending(row => row.Row.Number == first).ThenByDescending(row => special.Contains(row.Row.Number)).ThenBy(row => row.Row.Number).Take(MostRows)
            .OrderByDescending(row => row.Row.Number == first).ThenBy(row => row.Row.Number)];

        bool IsShown(RowOnItsWay row) => show switch
        {
            RowShow.Left => row.Left?.Stage == place,
            RowShow.Notes => row.Left?.Stage != place && NotesOf(stage, row, notes).Any(),
            RowShow.Errors => row.Left is null && row.Row.HeldBack,
            _ => true,
        };
    }

    private static IEnumerable<RowNote> NotesOf(RuleStage stage, RowOnItsWay row, RowNotes notes) => stage == RuleStage.Rows ? RowNotes.OfFile(row.Row) : notes.OfResult(row.Row);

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

    /// <returns>Each with the field that takes its value from it.</returns>
    private static List<(RuleColumn Column, int Place, string? Field)> ColumnsOf(BenchSource source)
    {
        var named = NamedBy(source, RuleStage.Rows).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fields = FieldViews.Naming(source.Input).Reverse().Where(field => source.ColumnOf(field) is not null).GroupBy(field => source.ColumnOf(field)!, StringComparer.OrdinalIgnoreCase).ToDictionary(one => one.Key, one => one.Last(), StringComparer.OrdinalIgnoreCase);
        return source.Look(table => table.Columns.Select((column, place) => (new RuleColumn(column.Name, null, named.Contains(column.Name)), place, fields.GetValueOrDefault(column.Name))).ToList());
    }

    /// <summary>The fields that have a value from somewhere, and those that a rule speaks of.</summary>
    private static List<(RuleColumn Column, int Place, string? Field)> FieldsOf(BenchSource source)
    {
        var named = NamedBy(source, RuleStage.Result).ToHashSet(StringComparer.Ordinal);
        var places = source.Input.Fields.Index().ToDictionary(field => field.Item.Id, field => field.Index);
        return [.. source.InOrder.Select(row => row.Field).Where(field => named.Contains(field.Id) || field.Required || ProfileEdit.IsFilled(ProfileEdit.Of(source.Draft.Content, field.Id)))
            .Select(field => (new RuleColumn(field.Name, field, named.Contains(field.Id)), places[field.Id], (string?)field.Id))];
    }

    private static IEnumerable<string> NamedBy(BenchSource source, RuleStage stage) => source.Input.ActiveRules().Where(one => one.Place.Stage == stage.ForEngine()).SelectMany(one => one.Rule.Names());

    private static RuleRow ToRow(BenchSource source, RuleStage stage, RowOnItsWay row, IReadOnlyList<(RuleColumn Column, int Place, string? Field)> columns, RowNotes notes)
    {
        var (number, place) = (row.Row.Number, stage.ForEngine());
        var before = stage == RuleStage.Rows ? source.Original(number) : null;
        return new RuleRow(number, row.Left?.Stage == place ? row.Left : null, stage == RuleStage.Result && row.Row.HeldBack, [.. NotesOf(stage, row, notes)], [.. columns.Select(column => Cell(column.Column, column.Place))]);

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
