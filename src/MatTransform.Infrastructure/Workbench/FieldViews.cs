using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>Draws one field: how its values are written, example rows before and after, and how the value of one row comes about.</summary>
internal static class FieldViews
{
    private const int MostRows = 60;
    private const int MostChips = 12;

    /// <param name="memory">Knows in which order the rows stood while somebody works on the field.</param>
    public static BenchView Draw(BenchSource source, BenchView view, FieldMark mark, PersonMemory memory)
    {
        var (field, mapping) = (mark.Row.Field, ProfileEdit.Of(source.Draft.Content, mark.Key));
        var findings = source.FindingsOf(mark.Key).OrderByDescending(finding => finding.Blocks).ToList();
        var withoutPrice = findings.Where(finding => finding.IsWithoutPrice).SelectMany(finding => finding.FirstRows).ToHashSet();
        var chips = Chips(source, field, mark.IsColumnGone ? null : mark.Column, view.Place.Shape, out var more);
        var chosen = chips.FirstOrDefault(chip => chip.IsChosen);
        var run = source.Look(source.Input.On);
        var what = $"{mark.Key} {mark.Column} {chosen?.Id}";
        var special = memory.Last(what).Concat(findings.SelectMany(finding => finding.FirstRows).Concat(chosen is null ? [] : RowsOf(source, field, mark.Column!, chosen.Id)).Concat(view.Place.Row is { } asked ? [asked] : []));
        var results = source.Run(run, special);

        var place = source.Input.Fields.Index().First(one => one.Item.Id == mark.Key).Index;
        var column = mark.Column is null ? -1 : source.Look(table => table.IndexOf(mark.Column));
        var title = source.Look(table => TitleOf(table, source.Input, column));
        var wrong = results.Values.Where(row => Of(row, mark.Key).Any(problem => problem.Blocks)).Select(row => row.Number).ToHashSet();
        var shown = chosen is null ? results.Values : results.Values.Where(row => IsWritten(row.Source.Cells[column], field, chosen.Id));
        var fresh = shown.OrderBy(row => wrong.Contains(row.Number) ? 0 : Of(row, mark.Key).Any() || withoutPrice.Contains(row.Number) ? 1 : 2).ThenBy(row => row.Number).Take(MostRows).Select(row => row.Number).ToList();
        wrong.IntersectWith(shown.Select(row => row.Number));
        var rows = memory.Order(what, source.Count.IsExact, wrong, fresh).Where(results.ContainsKey).Take(MostRows).Select(number => results[number]).ToList();
        var picked = rows.Find(row => row.Number == view.Place.Row) ?? (chosen is null && view.Place.Row is { } other ? results.GetValueOrDefault(other) : null)
            ?? rows.Find(row => wrong.Contains(row.Number) && IsFilled(row)) ?? rows.Find(IsFilled) ?? rows.FirstOrDefault(); // an empty one explains nothing

        var part = new FieldPart(mark, mapping, ReasonOf(source, mark), [.. findings.Select(finding => Solutions.Of(source, mark.Key, finding))], chips, more, title is { } at ? source.Look(table => table.Columns[at].Name) : null, [.. rows.Select(Example)],
            picked is null ? null : PathOf(source, run, picked, mapping, field), BenchViews.Next(view.Marks, mark.Key))
        {
            Picked = picked is null ? null : Example(picked),
            Currency = mark.IsFilled || !FirstMapping.IsForCurrency(field) ? null : CurrencyOf(source),
            IsGrouped = column >= 0 && field is { Type: FieldType.Text, Required: false } && IsGrouped(source, mark.Column!, column),
        };
        return view with { Field = part, Place = view.Place with { Row = picked?.Number, Shape = chosen?.Id } };

        bool IsFilled(ResultRow row) => column >= 0 && !row.Source.Cells[column].IsBlank;

        ExampleRow Example(ResultRow row) => new(row.Number, title is { } t ? row.Source.Cells[t] : Value.Empty, column < 0 ? Value.Empty : row.Source.Cells[column], new Outcome(row.Values[place], Of(row, mark.Key).FirstOrDefault()));
    }

    /// <summary>The only currency that stands in the prices; nothing when there are several, or spellings that nobody has looked at.</summary>
    private static string? CurrencyOf(BenchSource source)
    {
        var prices = source.Input.Fields.Where(field => field.Type == FieldType.Money).Select(field => source.ColumnOf(field.Id)).OfType<string>().Select(column => source.Known.Columns.GetValueOrDefault(column)).OfType<ColumnTally>().ToList();
        var found = prices.SelectMany(price => price.Shapes).Select(shape => PriceUnit.CurrencyIn(shape.First)).OfType<string>().Distinct().ToList();
        return found is [var only] && prices.TrueForAll(price => price.Others == 0) ? only : null;
    }

    /// <summary>In the first rows a new value stands at the first article and then again and again, and most cells between them are empty. A column with notes begins empty or says the same twice.</summary>
    private static bool IsGrouped(BenchSource source, string name, int column)
    {
        if (source.Input.ActiveRules().Any(one => one.Rule is FillFromAbove fill && string.Equals(fill.Column, name, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var cells = source.Start.Where(row => row.Cells.Count(cell => !cell.IsBlank) > 1).Select(row => row.Cells[column]).ToList();
        var filled = cells.Where(cell => !cell.IsBlank).Select(cell => cell.AsText()).ToList();
        return filled.Count > 1 && !cells[0].IsBlank && filled.Distinct(StringComparer.OrdinalIgnoreCase).Count() == filled.Count && filled.Count * 3 <= cells.Count;
    }

    /// <summary>What is wrong with the field in a row, the worst first.</summary>
    public static IEnumerable<Problem> Of(ResultRow row, string field) =>
        row.Problems.Where(problem => problem.Stage == Stage.Field && problem.FieldId == field).Select(problem => problem.Problem).OrderByDescending(problem => problem.Blocks);

    /// <summary>The column by which somebody recognises an article: what the second required text comes from, mostly its name. For that field itself the number is better.</summary>
    public static int? TitleOf(SourceTable table, RunInput input, int column = -1)
    {
        var named = Naming(input).Reverse().Select(field => ProfileEdit.ColumnOf(input.Profile, field)).OfType<string>();
        var texts = table.Columns.Index().Where(one => one.Item.SampleValues.Any(value => value.Kind == ValueKind.Text && value.AsText().Any(char.IsLetter))).Select(one => one.Index);
        return named.Select(table.IndexOf).Concat(texts).Where(at => at >= 0 && at != column).Cast<int?>().FirstOrDefault();
    }

    /// <summary>The fields that tell the articles apart: the number, which comes first, and mostly the name.</summary>
    public static IEnumerable<string> Naming(RunInput input) => input.Fields.Take(1).Concat(input.Fields.Skip(1).Where(field => field.Type == FieldType.Text).OrderByDescending(field => field.Required).Take(1)).Select(field => field.Id);

    private static Suggestion? ReasonOf(BenchSource source, FieldMark mark)
    {
        if (mark is { Column: null } or { IsColumnGone: true })
        {
            return null;
        }

        var names = source.Look(table => table.Columns.Select(column => column.Name).ToList());
        return FirstMapping.Suggest(names, source.Fields, source.Words).FirstOrDefault(one => one.FieldId == mark.Key && one.Column == mark.Column);
    }

    private static IReadOnlyList<Chip> Chips(BenchSource source, TargetField field, string? column, string? chosen, out int more)
    {
        more = 0;
        if (column is null || source.Count.Tally?.Columns.GetValueOrDefault(column) is not { } tally)
        {
            return [];
        }

        var all = (tally.Values ?? tally.Shapes).GroupBy(one => InField(one.Spelling, field)).Select(same => (Spelling: same.Key, Rows: same.Sum(one => one.Rows) + (same.Key == Spelling.PlainText && field.Type == FieldType.Text ? tally.OtherPatterns : 0), same.First().First, IsBad: same.Any(one => one.BadFor.Contains(field.Id))))
            .OrderByDescending(one => one.Rows).Select(one => ToChip(one.Spelling, one.Rows, one.First, one.IsBad, chosen)).ToList();
        more = Math.Max(0, all.Count - MostChips) + (tally.Values is null && field.Type != FieldType.Text ? tally.Others : 0);
        return all.Count <= MostChips ? all : [.. all.OrderByDescending(chip => chip.IsChosen || chip.IsBad).Take(MostChips).OrderByDescending(chip => chip.Rows)]; // an error is never among the "others"
    }

    private static Chip ToChip(string spelling, int rows, Value first, bool isBad, string? chosen)
    {
        var (id, kind) = (Spelling.IdOf(spelling), Spelling.KindOf(spelling));
        return new Chip(id, kind, kind == SpellingKind.Digits ? Spelling.DigitsOf(spelling) : 0, first, rows, isBad, id == chosen);
    }

    /// <summary>In a text field nobody asks how "Claw hammer 300 g" is written: it is a text like the others.</summary>
    private static string InField(string spelling, TargetField field) => field.Type == FieldType.Text && Spelling.KindOf(spelling) == SpellingKind.Pattern ? Spelling.PlainText : spelling;

    private static bool IsWritten(Value value, TargetField field, string id) => Spelling.IdOf(InField(Spelling.Of(value), field)) == id || Spelling.IdOf(Spelling.Same(value)) == id;

    private static IEnumerable<int> RowsOf(BenchSource source, TargetField field, string column, string id)
    {
        var tally = source.Count.Tally!.Columns[column];
        return (tally.Values ?? tally.Shapes).Where(one => Spelling.IdOf(InField(one.Spelling, field)) == id).SelectMany(one => one.FirstRows);
    }

    private static ValuePath PathOf(BenchSource source, Transformation run, ResultRow row, FieldMapping mapping, TargetField field)
    {
        var trace = run.Trace(row, field.Id);
        var profile = source.Input.Profile;
        var reached = mapping.Column is not null && (profile.SharedForAllFields || field.Type is FieldType.Text or FieldType.Gtin);
        var before = (Problem?)null;
        var shared = reached ? profile.SharedSteps.Select(step => Next(step.Step, step.Id, mapping.WithoutShared.Contains(step.Id))).ToList() : [];
        var own = mapping.Steps.Zip(StepKeys.Of(mapping.Steps), (step, key) => Next(step, key, isOffHere: false)).ToList();
        return new ValuePath(mapping.Column is null ? null : trace.Start, shared, own, EndOf(trace, row, field.Id));

        PathStep Next(Step step, string key, bool isOffHere)
        {
            var after = trace.Steps.FirstOrDefault(traced => ReferenceEquals(traced.Step, step))?.After;
            var shown = before is null ? after : null;
            before ??= after?.Problem;
            return new PathStep(step, key, isOffHere, shown);
        }
    }

    /// <summary>What goes out in the field, or why nothing does.</summary>
    public static Outcome EndOf(ValueTrace trace, ResultRow row, string field) => new(trace.Final, trace.Result.Problem is { Blocks: true } problem ? problem : Of(row, field).FirstOrDefault());
}
