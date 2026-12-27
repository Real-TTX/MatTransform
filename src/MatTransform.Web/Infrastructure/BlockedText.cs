using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;

namespace MatTransform.Web.Infrastructure;

/// <summary>Says why nothing can go out, with the field or the rule in front: the person knows those, and not what the supplier calls the columns.</summary>
public static class BlockedText
{
    /// <summary>When there are more, the file is another one altogether.</summary>
    private const int Most = 6;

    /// <summary>The sentences for all reasons. A missing column has one for every field and every rule that needs it.</summary>
    public static IEnumerable<string> Lines(IEnumerable<CheckReason> reasons, RunInput input)
    {
        ArgumentNullException.ThrowIfNull(reasons);
        var all = reasons.ToList();
        var lacks = LacksOf(all, input);
        return all.SelectMany(reason => reason.Code == CheckCode.ColumnsMissing && reason.Values.Count > Most ? [reason.Text(PageTexts.Language)] : Lines(reason, input, lacks)).Concat(IsOther(all) ? [] : lacks.Select(lack => RowRuleLook.Lack(input, lack)));
    }

    /// <summary>Where somebody begins to put it right.</summary>
    /// <param name="rules">What the rules have done.</param>
    public static string? PlaceOf(IEnumerable<CheckReason> reasons, RunInput input, IReadOnlyList<RuleTally> rules)
    {
        ArgumentNullException.ThrowIfNull(reasons);
        ArgumentNullException.ThrowIfNull(input);
        var all = reasons.ToList();
        return all.Find(reason => reason.Blocks) switch
        {
            { Code: CheckCode.ListMissing or CheckCode.HeaderMissing or CheckCode.Unreadable } => WorkPlace.Reading,
            { Code: CheckCode.ColumnsMissing } missing when missing.Values.SelectMany(column => FieldsOf(input, column)).FirstOrDefault() is { } field => WorkPlace.Of(field.Id),
            { Code: CheckCode.ColumnsMissing or CheckCode.RulesMissing or CheckCode.RuleFieldsGone or CheckCode.RuleIdle } => LacksOf(all, input) is [var first, ..] ? WorkPlace.Of(first.Place) : null,
            { Code: CheckCode.NoRowLeft } => RowRuleLook.LeftOut(input, rules) is [.., var last] ? last.Place : null, // it has left nothing over
            _ => null,
        };
    }

    /// <summary>What a reason still has to say when the fields and the rules have their own lines; nothing when they say it all.</summary>
    /// <param name="isSaid">A line of a field speaks of this column.</param>
    public static CheckReason? Rest(CheckReason reason, IReadOnlyList<RuleLack> lacks, Func<string, bool> isSaid)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(lacks);
        return reason.Code switch
        {
            CheckCode.ColumnsMissing => With(reason.Values.Where(column => !isSaid(column) && !Has(RuleFault.ColumnMissing, column))),
            CheckCode.RulesMissing => With(reason.Values.Where(name => !Has(RuleFault.RuleGone, name))),
            CheckCode.RuleFieldsGone => With(reason.Values.Where(name => !Has(RuleFault.FieldGone, name))),
            CheckCode.RuleIdle => lacks.Any(lack => lack.Fault == RuleFault.Idle) ? null : reason,
            _ => reason,
        };

        bool Has(RuleFault fault, string what) => lacks.Any(lack => lack.Fault == fault && string.Equals(lack.What, what, StringComparison.OrdinalIgnoreCase));

        CheckReason? With(IEnumerable<string> values) => values.ToList() is { Count: > 0 } rest ? new CheckReason(reason.Code, rest) : null;
    }

    private static IEnumerable<string> Lines(CheckReason reason, RunInput input, IReadOnlyList<RuleLack> lacks)
    {
        var fields = reason.Code == CheckCode.ColumnsMissing ? reason.Values.Select(column => (Column: column, Names: string.Join(", ", FieldsOf(input, column).Select(field => field.Name)))).Where(one => one.Names.Length > 0).ToList() : [];
        var lines = fields.Select(one => PageTexts.Get("Finding.Field", one.Names, TextOf(one.Column)));
        return Rest(reason, lacks, column => fields.Exists(one => one.Column == column)) switch
        {
            null => lines,
            { Code: CheckCode.ColumnsMissing } rest => lines.Concat(rest.Values.Select(TextOf)),
            var rest => lines.Append(rest.Text(PageTexts.Language)),
        };

        static string TextOf(string column) => new CheckReason(CheckCode.ColumnsMissing, PageTexts.ColumnOf(column)).Text(PageTexts.Language);
    }

    private static IReadOnlyList<RuleLack> LacksOf(IReadOnlyList<CheckReason> reasons, RunInput input) => RuleLack.Of(input, [.. reasons.Where(reason => reason.Code == CheckCode.ColumnsMissing).SelectMany(reason => reason.Values)]);

    private static bool IsOther(IReadOnlyList<CheckReason> reasons) => reasons.Any(reason => reason.Code == CheckCode.ColumnsMissing && reason.Values.Count > Most);

    private static IEnumerable<TargetField> FieldsOf(RunInput input, string column) =>
        input.Fields.Where(field => string.Equals(ProfileEdit.ColumnOf(input.Profile, field.Id), column, StringComparison.OrdinalIgnoreCase));
}
