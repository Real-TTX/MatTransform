using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>Says for which field a column is missing: the person knows their fields, and not what the supplier calls them.</summary>
public static class MissingColumns
{
    /// <summary>When there are more, the file is another one altogether.</summary>
    private const int Most = 6;

    /// <summary>The sentences for a reason. A missing column has one of its own, with the field in front.</summary>
    public static IEnumerable<string> Lines(CheckReason reason, RunInput input)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(input);
        return reason.Code == CheckCode.ColumnsMissing && reason.Values.Count <= Most
            ? reason.Values.Select(column => string.Join(", ", FieldsOf(input, column).Select(field => field.Name)) is { Length: > 0 } fields ? PageTexts.Get("Finding.Field", fields, TextOf(column)) : TextOf(column))
            : [reason.Text(PageTexts.Language)];

        static string TextOf(string column) => new CheckReason(CheckCode.ColumnsMissing, PageTexts.ColumnOf(column)).Text(PageTexts.Language);
    }

    /// <summary>Where somebody begins to put it right.</summary>
    public static string? PlaceOf(IEnumerable<CheckReason> reasons, RunInput input)
    {
        ArgumentNullException.ThrowIfNull(reasons);
        ArgumentNullException.ThrowIfNull(input);
        return reasons.FirstOrDefault(reason => reason.Blocks) switch
        {
            { Code: CheckCode.ColumnsMissing } missing => missing.Values.SelectMany(column => FieldsOf(input, column)).FirstOrDefault() is { } field ? WorkPlace.Of(field.Id) : null,
            { Code: CheckCode.ListMissing or CheckCode.HeaderMissing or CheckCode.Unreadable } => WorkPlace.Reading,
            _ => null,
        };
    }

    private static IEnumerable<Engine.Mapping.TargetField> FieldsOf(RunInput input, string column) =>
        input.Fields.Where(field => string.Equals(ProfileEdit.ColumnOf(input.Profile, field.Id), column, StringComparison.OrdinalIgnoreCase));
}
