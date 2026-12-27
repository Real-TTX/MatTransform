using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Profiles;

/// <summary>
/// The changes somebody can make to a profile. Each gives a new profile and touches nothing else. Steps are named by their field and their place in the list; the place
/// <see cref="All"/> stands for the steps that all fields share.
/// </summary>
public static class ProfileEdit
{
    public const string All = "all";

    /// <summary>The steps of a field, or the shared ones.</summary>
    public static IReadOnlyList<Step> StepsOf(ProfileContent content, string field)
    {
        ArgumentNullException.ThrowIfNull(content);
        return field == All ? [.. content.Profile.SharedSteps.Select(shared => shared.Step)] : Of(content, field).Steps;
    }

    public static FieldMapping Of(ProfileContent content, string field)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content.Profile.Fields.FirstOrDefault(mapping => mapping.FieldId == field) ?? new FieldMapping(field);
    }

    public static string? ColumnOf(Profile profile, string field)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Fields.FirstOrDefault(mapping => mapping.FieldId == field)?.Column;
    }

    /// <summary>Whether the field gets a value from somewhere.</summary>
    public static bool IsFilled(FieldMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        return mapping.Column is not null || mapping.Steps.Any(step => !step.Off && step is FixedValue or WhenEmpty or WhenEmptyColumn or AppendColumn or SavedSteps);
    }

    /// <param name="column">Nothing when no column belongs to the field any more.</param>
    /// <param name="first">The steps without which the column cannot be read; they go in when the field has none.</param>
    public static ProfileContent SetColumn(ProfileContent content, string field, string? column, IReadOnlyList<Step> first)
    {
        var mapping = Of(content, field);
        var steps = mapping.Steps.Where(step => column is null || step is not FixedValue).ToList();
        steps = steps is [] or [FirstNumber { Off: false }] ? [.. first] : steps; // the lonely one was put in by the last column
        return Put(content, mapping with { Column = column, Steps = steps });
    }

    /// <summary>Puts a step where it does something. The same value everywhere needs no column and no other step.</summary>
    /// <param name="at">The place it got.</param>
    public static ProfileContent AddStep(ProfileContent content, string field, Step step, out int at)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (step is FixedValue && field != All)
        {
            at = 0;
            return Put(content, Of(content, field) with { Column = null, Steps = [step] });
        }

        var steps = StepCatalog.Add(StepsOf(content, field), step);
        at = steps.Index().First(one => ReferenceEquals(one.Item, step)).Index;
        var shared = content.Profile.SharedSteps.ToList();
        if (field == All)
        {
            shared.Insert(at, new SharedStep(Keys.New(), step));
        }

        return field == All ? content with { Profile = content.Profile with { SharedSteps = shared } } : Put(content, Of(content, field) with { Steps = steps });
    }

    /// <exception cref="NotFoundException">There is no step at this place.</exception>
    public static ProfileContent ChangeStep(ProfileContent content, string field, int at, Step step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Replace(content, field, at, old => step with { Off = old.Off });
    }

    /// <exception cref="NotFoundException">There is no step at this place.</exception>
    public static ProfileContent SwitchStep(ProfileContent content, string field, int at) => Replace(content, field, at, old => old with { Off = !old.Off });

    /// <exception cref="NotFoundException">There is no step at this place.</exception>
    public static ProfileContent RemoveStep(ProfileContent content, string field, int at)
    {
        Demand(content, field, at);
        return field == All
            ? WithoutShared(content, content.Profile.SharedSteps[at].Id)
            : Put(content, Of(content, field) with { Steps = [.. StepsOf(content, field).Where((_, place) => place != at)] });
    }

    /// <param name="order">The old places in their new order.</param>
    /// <exception cref="ConflictException">These are not the steps there are.</exception>
    public static ProfileContent SortSteps(ProfileContent content, string field, IReadOnlyList<int> order)
    {
        ArgumentNullException.ThrowIfNull(content);
        var steps = StepsOf(content, field);
        if (!order.Order().SequenceEqual(Enumerable.Range(0, steps.Count)))
        {
            throw new ConflictException();
        }

        return field == All
            ? content with { Profile = content.Profile with { SharedSteps = [.. order.Select(place => content.Profile.SharedSteps[place])] } }
            : Put(content, Of(content, field) with { Steps = [.. order.Select(place => steps[place])] });
    }

    /// <summary>Switches a shared step off for one field, or on again.</summary>
    /// <exception cref="NotFoundException">There is no such shared step.</exception>
    public static ProfileContent SwitchHere(ProfileContent content, string field, string shared)
    {
        var mapping = Of(content, field);
        if (content.Profile.SharedSteps.All(step => step.Id != shared))
        {
            throw new NotFoundException();
        }

        return Put(content, mapping with { WithoutShared = mapping.WithoutShared.Contains(shared) ? [.. mapping.WithoutShared.Where(id => id != shared)] : [.. mapping.WithoutShared, shared] });
    }

    /// <summary>Whether the shared steps reach all fields or only those with text.</summary>
    public static ProfileContent Reach(ProfileContent content, bool allFields)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content with { Profile = content.Profile with { SharedForAllFields = allFields } };
    }

    public static ProfileContent Read(ProfileContent content, ReadOptions reading, Engine.Values.NumberStyle? numbers, Engine.Values.DateStyle? dates)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content with { Profile = content.Profile with { Reading = reading, Numbers = numbers, Dates = dates } };
    }

    /// <summary>The mappings go over to another target where a field has the same technical name; the other fields begin with what is proposed for them.</summary>
    public static ProfileContent Move(ProfileContent content, IReadOnlyList<TargetField> from, string target, IReadOnlyList<TargetField> to, IReadOnlyList<string> outputs, IReadOnlyList<FieldMapping> proposed)
    {
        ArgumentNullException.ThrowIfNull(content);
        var old = new Dictionary<string, FieldMapping>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in from)
        {
            if (content.Profile.Fields.FirstOrDefault(mapping => mapping.FieldId == field.Id) is { } mapping && IsFilled(mapping))
            {
                old.TryAdd(field.TechnicalName, mapping);
            }
        }

        var kept = to.Where(field => old.ContainsKey(field.TechnicalName)).Select(field => old[field.TechnicalName] with { FieldId = field.Id }).ToList();
        var used = kept.Select(mapping => mapping.Column).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rest = proposed.Where(mapping => kept.TrueForAll(other => other.FieldId != mapping.FieldId) && !used.Contains(mapping.Column));
        return content with { Target = target, Outputs = outputs, Profile = content.Profile with { Fields = [.. kept, .. rest], ResultRules = [] } };
    }

    private static ProfileContent Replace(ProfileContent content, string field, int at, Func<Step, Step> change)
    {
        Demand(content, field, at);
        return field == All
            ? content with { Profile = content.Profile with { SharedSteps = [.. content.Profile.SharedSteps.Select((shared, place) => place == at ? shared with { Step = change(shared.Step) } : shared)] } }
            : Put(content, Of(content, field) with { Steps = [.. StepsOf(content, field).Select((step, place) => place == at ? change(step) : step)] });
    }

    private static void Demand(ProfileContent content, string field, int at)
    {
        if (at < 0 || at >= StepsOf(content, field).Count)
        {
            throw new NotFoundException();
        }
    }

    private static ProfileContent WithoutShared(ProfileContent content, string id) => content with
    {
        Profile = content.Profile with
        {
            SharedSteps = [.. content.Profile.SharedSteps.Where(shared => shared.Id != id)],
            Fields = [.. content.Profile.Fields.Select(field => field.WithoutShared.Contains(id) ? field with { WithoutShared = [.. field.WithoutShared.Where(other => other != id)] } : field)],
        },
    };

    /// <summary>A field without anything is no part of the profile.</summary>
    private static ProfileContent Put(ProfileContent content, FieldMapping mapping)
    {
        var others = content.Profile.Fields.Where(other => other.FieldId != mapping.FieldId);
        return content with { Profile = content.Profile with { Fields = mapping is { Column: null, Steps: [], WithoutShared: [] } ? [.. others] : [.. others, mapping] } };
    }
}
