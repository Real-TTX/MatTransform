using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Deliveries;

/// <summary>A file that comes out, with what it is called.</summary>
public sealed record RunOutput(string Key, string Name, Output Output);

/// <summary>Everything that turns a file into articles, taken together at one moment. With it a result can be explained later, whatever has become of the target and its rules.</summary>
/// <param name="Profile">With the time zone of the installation and without fields that are gone.</param>
/// <param name="Rules">The saved rules that the profile names, by their key.</param>
/// <param name="GoneFields">Fields that had a mapping and are no longer there.</param>
public sealed record RunInput(Profile Profile, IReadOnlyList<TargetField> Fields, IReadOnlyDictionary<string, RuleContent> Rules, IReadOnlyDictionary<string, string> RuleNames, IReadOnlyList<RunOutput> Outputs,
    IReadOnlyList<string> GoneFields)
{
    /// <summary>The prices that an article normally has, in the order of the target. Those of the tiers are not among them: most articles have none.</summary>
    public IReadOnlyList<string> Prices { get; init; } = [];

    /// <summary>What the fields are called that a rule for the result needs and that are no longer there, by their id. Nothing can go out without them.</summary>
    public IReadOnlyDictionary<string, string> GoneRuleFields { get; init; } = new Dictionary<string, string>();

    /// <summary>The fields a rule can speak of, for its sentence.</summary>
    public IReadOnlyDictionary<string, RuleField> RuleFields() => RuleTerms.Of(Fields, [.. GoneRuleFields.Select(gone => new GoneField(gone.Key, gone.Value))]);

    /// <summary>The rule as it stands in the profile; nothing when it has none there.</summary>
    public RowRule? RuleAt(RulePlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return (place.Stage == Stage.Rows ? Profile.RowRules : Profile.ResultRules).ElementAtOrDefault(place.Rule);
    }

    /// <summary>What the rule does: a saved one stands for another. Nothing when that is gone.</summary>
    public RowRule? Meant(RowRule rule) => rule is SavedRowRule saved ? Rules.GetValueOrDefault(saved.Name)?.Row : rule;

    /// <summary>The rules for rows that run, a saved one with what it stands for.</summary>
    public IEnumerable<(RulePlace Place, RowRule Rule)> ActiveRules() =>
        from stage in new[] { RuleStage.Rows, RuleStage.Result }
        from one in RuleEdit.Of(Profile, stage).Index()
        where !one.Item.Off && Meant(one.Item) is { Off: false }
        select (new RulePlace(stage.ForEngine(), one.Index), Meant(one.Item)!);

    /// <summary>A rule can do nothing where it stands, or a step for all fields speaks of another column, which it does not know. Somebody thinks it does something, so nothing goes out.</summary>
    public bool IsIdle() => ActiveRules().Any(one => one.Rule.IsIdle(one.Place.Stage == Stage.Rows ? RuleStage.Rows : RuleStage.Result))
        || Profile.SharedSteps.Any(shared => Steps(shared.Step, []).Any(step => step is AppendColumn or WhenEmptyColumn));

    /// <summary>How often the rows have to go by until the first article is known: which of several rows is the last one is only seen at the end.</summary>
    public int Rounds() => 1 + ActiveRules().Count(one => one.Rule is DropRepeated { Keep: Occurrence.Last });

    /// <summary>Names how empty cells are filled. A filled row belongs to these rules only; nothing when no cell is filled.</summary>
    public string? FillHash() => ActiveRules().Any(one => one.Rule is FillFromAbove) ? EngineJson.HashOf(ActiveRules().Where(one => one.Place.Stage == Stage.Rows).Select(one => one.Rule)) : null;

    /// <summary>The same for everything that gives the same values. Neither the name of a field counts nor the order in which the fields were mapped.</summary>
    public string InputHash() => EngineJson.HashOf(new { Profile = Profile with { Fields = [.. Profile.Fields.OrderBy(field => field.FieldId, StringComparer.Ordinal)] }, Rules, Fields = Fields.Select(field => new { field.Id, field.Type, field.Required, field.Minimum, field.Maximum }) });

    /// <summary>The same for everything that gives files that look the same.</summary>
    public string OutputHash() => EngineJson.HashOf(new { Outputs, Fields = Fields.Select(field => new { field.Id, field.TechnicalName }) });

    /// <summary>What somebody has looked at when they say that it may go out. With another one by now they have not.</summary>
    public string Seen() => InputHash() + OutputHash();

    /// <summary>What the profile makes of a list. A new field of the target that it does not fill is no other result, and nobody has to look at the list because of it.</summary>
    public string Basis()
    {
        var needed = ActiveRules().Where(one => one.Place.Stage == Stage.Result).SelectMany(one => one.Rule.Names()).ToHashSet(StringComparer.Ordinal);
        return (this with { Fields = [.. Fields.Where(field => field.Required || needed.Contains(field.Id) || Profile.Fields.Any(mapping => mapping.FieldId == field.Id && ProfileEdit.IsFilled(mapping)))] }).Seen();
    }

    /// <summary>Whether the field stands in one of the files.</summary>
    public bool Carries(string field) => Outputs.Any(output => Carries(output.Output, field));

    /// <summary>What is worth a word. A missing price is, when it is one of <see cref="ExpectedPrices"/>.</summary>
    public IReadOnlyList<CountedFinding> Relevant(IEnumerable<CountedFinding> findings)
    {
        var prices = ExpectedPrices();
        return [.. findings.Where(finding => !finding.IsWithoutPrice || prices.Contains(finding.Field!))];
    }

    /// <summary>
    /// The prices that every article should have: those whose field stands in one of the files. When nobody has mapped the field that counts for the first price only: a supplier who names no
    /// list price would get the same hint with every list.
    /// </summary>
    public IReadOnlyList<string> ExpectedPrices()
    {
        var prices = Prices.Where(Carries).ToList();
        prices.RemoveAll(price => price != prices[0] && !Profile.Fields.Any(field => field.FieldId == price && ProfileEdit.IsFilled(field)));
        return prices;
    }

    /// <summary>Signs that one of the files cannot hold and that are replaced there.</summary>
    /// <param name="signs">Those that stand in each field.</param>
    public string Replaced(IReadOnlyDictionary<string, string> signs) => string.Concat(Outputs
        .SelectMany(output => OutputWriter.Unknown(output.Output.Format, signs.Where(one => Carries(output.Output, one.Key)).SelectMany(one => one.Value.EnumerateRunes()))).Distinct().Order());

    /// <summary>Outputs that would stop at the first row. Nothing is read for that.</summary>
    public IReadOnlyList<BrokenOutput> Broken()
    {
        var broken = new List<BrokenOutput>();
        foreach (var output in Outputs)
        {
            try
            {
                OutputWriter.Write(Stream.Null, output.Output, Fields, []);
            }
            catch (OutputException ex)
            {
                broken.Add(new BrokenOutput(output.Name, ex.Problem, ex.Detail ?? ""));
            }
        }

        return broken;
    }

    /// <summary>The run over a table. Several may work on one table, as long as only one of them reads the file.</summary>
    public Transformation On(SourceTable table) => new(table, Fields, Profile, Library());

    /// <summary>The shared steps alone, to see what they change: the fields hold what comes out of them and nothing is read as a number.</summary>
    public Transformation SharedOn(SourceTable table)
    {
        var fields = Fields.Where(field => Profile.SharedForAllFields || field.Type is FieldType.Text or FieldType.Gtin).Select(field => new TargetField(field.Id, field.Name, field.TechnicalName, FieldType.Text)).ToList();
        var ids = fields.Select(field => field.Id).ToHashSet(StringComparer.Ordinal);
        var mappings = Profile.Fields.Where(mapping => mapping.Column is not null && ids.Contains(mapping.FieldId)).Select(mapping => mapping with { Steps = [] });
        return new Transformation(table, fields, Profile with { Fields = [.. mappings], RowRules = [], ResultRules = [], SharedForAllFields = true }, Library());
    }

    /// <summary>The steps that run for a field, a saved rule with what stands behind its name. Those for all fields are not among them.</summary>
    public IEnumerable<Step> StepsOf(string field) => (Profile.Fields.LastOrDefault(mapping => mapping.FieldId == field)?.Steps ?? []).SelectMany(step => Steps(step, []));

    /// <summary>The same with those for all fields, as far as they reach this one.</summary>
    public IEnumerable<Step> AllStepsOf(string field)
    {
        var mapping = Profile.Fields.LastOrDefault(mapping => mapping.FieldId == field);
        var isReached = mapping?.Column is not null && (Profile.SharedForAllFields || Fields.Any(one => one.Id == field && one.Type is FieldType.Text or FieldType.Gtin));
        return (isReached ? Profile.SharedSteps.Where(shared => !mapping!.WithoutShared.Contains(shared.Id)).SelectMany(shared => Steps(shared.Step, [])) : []).Concat(StepsOf(field));
    }

    /// <summary>The step, or what stands behind its name.</summary>
    private IEnumerable<Step> Steps(Step step, IReadOnlyList<string> callers) => step.Off ? []
        : step is SavedSteps saved && !callers.Contains(saved.Name) ? (Rules.GetValueOrDefault(saved.Name)?.Steps ?? []).SelectMany(inner => Steps(inner, [.. callers, saved.Name]))
        : [step];

    private static bool Carries(Output output, string field) => output.AllOtherFields || output.Fields.Contains(field);

    private RuleLibrary Library() => new()
    {
        Steps = Rules.Where(rule => rule.Value.Steps is not null).ToDictionary(rule => rule.Key, rule => rule.Value.Steps!, StringComparer.Ordinal),
        Rows = Rules.Where(rule => rule.Value.Row is not null).ToDictionary(rule => rule.Key, rule => rule.Value.Row!, StringComparer.Ordinal),
    };
}
