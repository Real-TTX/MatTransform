using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Deliveries;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>Draws the workbench for one place out of what is known at this moment.</summary>
internal static class BenchViews
{
    /// <summary>The file cannot be shown, or not yet: only what stands in the draft itself.</summary>
    public static BenchView Closed(BenchDraft draft, BenchPlace place, PreparedRun prepared, BenchCount count, DeliveryReason? failure)
    {
        var marks = BenchSource.InOrderOf(prepared.Target.Fields).Select(field =>
        {
            var mapping = ProfileEdit.Of(draft.Content, field.Field.Id);
            var filled = ProfileEdit.IsFilled(mapping);
            return new FieldMark(field, filled || !field.Field.Required ? FieldStatus.Empty : FieldStatus.Error, filled, mapping.Column, IsColumnGone: false);
        });
        return new BenchView(draft, place, prepared.Rules, count, failure, [.. marks], []) { Gone = prepared.GoneOf(draft.Content), Input = prepared.Input, Output = place.Station == BenchStation.Output ? OutputViews.Closed(prepared, draft.Content.Outputs) : null };
    }

    public static BenchView Open(BenchSource source, BenchPlace place, PreparedRun prepared, PersonMemory memory)
    {
        var marks = source.InOrder.Select(field => Mark(source, field)).ToList();
        var at = place.Station == BenchStation.Fields && place.Field != ProfileEdit.All ? place with { Field = (marks.Find(mark => mark.Key == place.Field) ?? First(marks))?.Key } : place;
        var view = new BenchView(source.Draft, at, prepared.Rules, source.Count, null, marks, source.Columns())
        {
            Gone = prepared.GoneOf(source.Draft.Content),
            Others = source.Look(table => OtherLists.Of(table, source.Draft.Content)),
            Input = prepared.Input,
            Lacks = RuleViews.Lacks(source),
        };
        return at switch
        {
            { Rules: { } rules } when RuleViews.Draw(source, rules, at) is var part => view with { RowRules = part, Place = at.With(part.Show) with { IsWide = part.IsWide } },
            { Station: not BenchStation.Fields } or { Field: null } => view,
            { Field: ProfileEdit.All } => view with { Shared = SharedOf(source, marks) },
            _ => FieldViews.Draw(source, view, marks.Find(mark => mark.Key == at.Field)!, memory),
        };
    }

    /// <summary>The next field below with something to look at, else the first one above with an error.</summary>
    public static FieldRow? Next(IReadOnlyList<FieldMark> marks, string field)
    {
        var below = marks.SkipWhile(mark => mark.Key != field).Skip(1).FirstOrDefault(mark => mark.Status is FieldStatus.Error or FieldStatus.Hint);
        return (below ?? marks.TakeWhile(mark => mark.Key != field).FirstOrDefault(mark => mark.Status == FieldStatus.Error))?.Row;
    }

    /// <summary>Where somebody begins who has not chosen a field. A target without fields has none.</summary>
    private static FieldMark? First(List<FieldMark> marks) => marks.Find(mark => mark.Status == FieldStatus.Error) ?? marks.Find(mark => mark.Status == FieldStatus.Hint) ?? marks.FirstOrDefault();

    private static FieldMark Mark(BenchSource source, FieldRow field)
    {
        var mapping = ProfileEdit.Of(source.Draft.Content, field.Field.Id);
        var gone = mapping.Column is { } column && source.Look(table => table.IndexOf(column)) < 0;
        var filled = ProfileEdit.IsFilled(mapping);
        var findings = source.FindingsOf(field.Field.Id).ToList();
        var status = gone || findings.Exists(finding => finding.Blocks) || (!filled && field.Field.Required) ? FieldStatus.Error
            : findings.Count > 0 ? FieldStatus.Hint
            : filled ? FieldStatus.Good
            : FieldStatus.Empty;
        return new FieldMark(field, status, filled, mapping.Column, gone);
    }

    private static SharedPart SharedOf(BenchSource source, IReadOnlyList<FieldMark> marks)
    {
        var reached = marks.Where(mark => mark is { Column: not null, IsColumnGone: false } && (source.Input.Profile.SharedForAllFields || mark.Row.Field.Type is Engine.Mapping.FieldType.Text or Engine.Mapping.FieldType.Gtin));
        return new SharedPart([.. reached.Select(mark => new SharedLine(mark.Row, source.Known.Shared.GetValueOrDefault(mark.Key)))], marks.FirstOrDefault()?.Row);
    }
}
