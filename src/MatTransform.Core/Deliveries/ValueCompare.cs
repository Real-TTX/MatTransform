using System.Globalization;
using MatTransform.Core.Documents;
using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Deliveries;

/// <summary>What has become of everything that is no price, and in how many articles a field has a value.</summary>
internal sealed class ValueCompare(DeliveryRun last, DeliveryRun run, SameArticles same)
{
    /// <summary>A field with fewer values than this never told much.</summary>
    private const int ManyValues = 4;

    /// <summary>
    /// A column that is mixed up with another one changes in every article. A stock does too, and somebody has let it go: from then on that is what the field is like. A name or an EAN is never like
    /// that.
    /// </summary>
    public IEnumerable<CheckReason> Of(IReadOnlyList<TargetField> fields, string supplier)
    {
        var values = fields.Where(field => field.Type != FieldType.Money).ToList();
        var special = values.Select(field => (Field: field.Id, Reason: Special(field))).Where(one => one.Reason is not null).ToDictionary(one => one.Field, one => one.Reason!, StringComparer.Ordinal);
        var changed = values.Where(field => !special.ContainsKey(field.Id) && !IsLaterDay(field)).Select(field => (Field: field, Now: same.Changes(field.Id)))
            .Where(one => one.Now.Changed > RunCompare.Few && one.Now.Changed * 2 >= one.Now.Compared && (IsName(one.Field) || Before(one.Field) is not { Always: true })).ToList();
        if (same.Names() is { Other: > 0 } names && names.Other * 2 >= names.Compared && changed.Exists(one => IsTelling(one.Field) && IsFilledAlike(one.Field)))
        {
            yield return new CheckReason(CheckCode.OtherNames, RunCompare.Of(names.Other), RunCompare.Of(names.Compared), supplier);
            changed.RemoveAll(one => IsTelling(one.Field));
        }

        foreach (var reason in special.Values.Concat(changed.Select(one => new CheckReason(CheckCode.ValuesChanged, one.Field.Name, RunCompare.Of(one.Now.Changed), RunCompare.Of(one.Now.Compared)))))
        {
            yield return reason;
        }
    }

    /// <summary>A field that is empty in more articles than last time, or was empty nearly everywhere and is not any more: then another column stands there.</summary>
    public CheckReason? Filled(TargetField field)
    {
        if (Before(field) is not { } before || Now(field) is not { } now)
        {
            return null;
        }

        if (before.Filled * 5L < last.Good && now.Filled * 2L > run.Good && IsFilledAlike(field))
        {
            return now.Filled > RunCompare.Few ? new CheckReason(CheckCode.FieldFilled, field.Name, RunCompare.Of(now.Filled), RunCompare.Of(run.Good), RunCompare.Of(before.Filled)) { Example = same.Filled(field.Id) } : null;
        }

        var (missing, was) = (run.Good - now.Filled, last.Good - before.Filled);
        var (share, usual) = ((decimal)missing / run.Good, (decimal)was / Math.Max(1, last.Good));
        var isMore = field.Type != FieldType.Money ? share > (usual * 1.2m) + 0.1m
            : was == 0 || missing > RunCompare.Tolerated(was) || share > usual + 0.1m; // where every article had its price, one without is news
        return before.Filled > 0 && missing > was && isMore ? new CheckReason(CheckCode.FieldMissing, field.Name, RunCompare.Of(missing), RunCompare.Of(was)) : null;
    }

    /// <summary>
    /// The levels for the next list to be compared with. A stock changes in half of the articles one month and in a third the next, and nobody has to hear of it again. The same list once more says
    /// nothing about what usually changes.
    /// </summary>
    public IReadOnlyList<FieldLevel> Remembered()
    {
        var changes = run.Levels.Select(level => same.Changes(level.Field)).ToList();
        var isSameAgain = run.Prices.Length > 0 && run.Prices == last.Prices && run.Input.Fields.Zip(changes).All(one => one.First.Type is FieldType.Money or FieldType.Date or FieldType.DateTime || one.Second.Changed == 0);
        return [.. run.Input.Fields.Zip(run.Levels, changes).Select(one =>
        {
            var was = Before(one.First) is { Always: true };
            return one.Second with { Always = isSameAgain || one.Third.Compared == 0 ? was : one.Third.Changed * (was ? 4 : 2) >= one.Third.Compared };
        })];
    }

    /// <summary>One day in all articles that is more than a year away, like 2072 instead of 2027. When the last list had such a day too it is what the supplier writes, like "valid until 2099".</summary>
    /// <param name="last">The last list; nothing when this is the first one.</param>
    public static CheckReason? Far(DeliveryRun? last, DeliveryRun run, TargetField field, DateOnly today) =>
        DayOf(run, field) is { } day && day > today.AddYears(1) && !(last is not null && DayOf(last, field) > today.AddYears(1))
            ? new CheckReason(CheckCode.FarDate, field.Name, day.ToString("O", CultureInfo.InvariantCulture)) : null;

    private static DateOnly? DayOf(DeliveryRun run, TargetField field) =>
        IsDate(field) && RunCompare.LevelOf(run, field.Id) is { Only: { } only } level && level.Filled * 2 >= run.Good && DateTime.TryParse(only, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? DateOnly.FromDateTime(day) : null;

    /// <summary>What says more than that the field has changed.</summary>
    private CheckReason? Special(TargetField field)
    {
        if (Before(field) is not { } before || Now(field) is not { } now)
        {
            return null;
        }

        if (IsOneDay(field, before, now))
        {
            return string.CompareOrdinal(now.Only, before.Only) < 0 ? new CheckReason(CheckCode.OlderDate, field.Name, now.Only!, before.Only!) : null;
        }

        if (!IsDate(field) && now.Only is { } only && now.Filled > RunCompare.Few && now.Filled * 2 >= run.Good && last.Articles.Different(field.Id) >= ManyValues)
        {
            return new CheckReason(CheckCode.OneValue, field.Name, RunCompare.Of(now.Filled), only, field.Type.ToString());
        }

        return now.Broken is { } broken && (before.Broken is { } old ? broken.Articles > RunCompare.Tolerated(old.Articles) : RunCompare.IsMany(broken.Articles, run.Good))
            ? new CheckReason(CheckCode.BrokenLetters, field.Name, RunCompare.Of(broken.Articles), broken.Example) : null;
    }

    /// <summary>"Valid from" is another day in every list, and a later one is what everybody expects.</summary>
    private bool IsLaterDay(TargetField field) => Before(field) is { } before && Now(field) is { } now && IsOneDay(field, before, now);

    private bool IsOneDay(TargetField field, FieldLevel before, FieldLevel now) =>
        IsDate(field) && before.Only is not null && now.Only is not null && before.Filled * 2 >= last.Good && now.Filled * 2 >= run.Good;

    private static bool IsDate(TargetField field) => field.Type is FieldType.Date or FieldType.DateTime;

    private bool IsName(TargetField field) => field.Type == FieldType.Gtin || IsTelling(field);

    private bool IsTelling(TargetField field) => last.Articles.Telling.Contains(field.Id);

    /// <summary>The profile still fills the field the same way. When it does not, other values come from the profile, and nobody has to ask whether it is the right file.</summary>
    private bool IsFilledAlike(TargetField field) => MappingOf(last, field) == MappingOf(run, field);

    private static string MappingOf(DeliveryRun run, TargetField field) => EngineJson.HashOf(run.Input.Profile.Fields.Where(mapping => mapping.FieldId == field.Id));

    private FieldLevel? Before(TargetField field) => RunCompare.LevelOf(last, field.Id);

    private FieldLevel? Now(TargetField field) => RunCompare.LevelOf(run, field.Id);
}
